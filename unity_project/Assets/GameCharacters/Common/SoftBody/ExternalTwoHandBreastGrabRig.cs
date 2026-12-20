using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Reusable runtime/preview rig that masks an external Humanoid character (e.g., Superhero_Male_HeadlessNoShorts)
    /// down to ONLY its two hands (wrists + palms + fingers) and poses both hands cleanly on the deeper lateral sides
    /// ("奥側・側面") of a single target breast (default: Milltina's Right breast), with:
    ///   - Wide lateral-flank separation so the two hands never touch or collide with each other
    ///   - Diagonally-upward wrist orientation (matching a standing person reaching down to a kneeling character)
    ///   - Flush soft-nest palm placement (-4.5mm CPU -> 0.0mm flush GPU contact via GPZ_Squish with zero air gap)
    ///   - Strictly positive anatomical curl (zero backward hyperextension on thumbs or fingers!) conforming tightly along the breast
    ///   - Yaw-dominant outward clearance spread on the opposite (ungrabbed) breast so the inner hand never clips it.
    /// </summary>
    [DefaultExecutionOrder(12400)]
    public class ExternalTwoHandBreastGrabRig : MonoBehaviour
    {
        [Header("Target Character References")]
        public SoftBodyBreastController targetSoftBody;
        public SkinnedMeshRenderer targetBodyMesh;
        public GPZOpenXRContactBridge targetGpzBridge;
        public bool grabLeftBreast = false; // false = Right breast (Breast_R)

        [Header("External Hands Model Instance")]
        public GameObject externalCharacterInstance;
        public bool maskToHandsOnly = true;
        [Tooltip("Uniform scale multiplier on the external hands (0 = auto-fit to realistic hand length relative to Milltina).")]
        [Range(0f, 1.4f)] public float handScaleOverride = 0.0f;
        [Tooltip("When true, enables the 3-DOF real-skin-vertex finger/thumb conform + knuckle-ridge palm roll + frame-12 live settled breast re-calibration on ALL body variants (Cow0/Cow100/PlusXL), eliminating floating fingers on curved Cow0/Cow100 breasts.")]
        public bool useExactSkinFingerConformAllVariants = false;

        [Header("Lateral Deep-Side ('側面・奥側') & Flush Contact Framing")]
        [Tooltip("Depth shift toward chest wall in Chest -Z (meters, positive = deeper back toward chest / 奥側, away from nipple tip!).")]
        [Range(-0.02f, 0.05f)] public float grabBackDepthMeters = 0.006f;
        [Tooltip("Soft palm nest into un-squished CPU breast skin (-0.0035m nests flush so GPZ_Squish stops at exact 0.0mm with zero air gap!).")]
        [Range(-0.010f, 0.008f)] public float palmClearanceMeters = -0.0035f;
        [Tooltip("Finger inner-skin contact margin on un-squished CPU breast skin (-0.0010m = snug smooth cling along breast!).")]
        [Range(-0.006f, 0.006f)] public float fingerClearanceMeters = -0.0010f;
        [Tooltip("Maximum allowed outward palm safety nudge (meters; kept small so palms NEVER float away from the breast!).")]
        [Range(0.000f, 0.010f)] public float maxOutwardPalmNudgeMeters = 0.0040f;
        [Tooltip("Minimum anatomical finger flexion curl (deg, strictly > 0 so fingers NEVER hyperextend backward!).")]
        [Range(1f, 20f)] public float minFingerCurlDeg = 3f;
        [Tooltip("Maximum finger flexion curl (deg) on Proximal joint when wrapping cleanly along the breast flanks.")]
        [Range(10f, 40f)] public float maxFingerCurlDeg = 22f;
        [Tooltip("Minimum / maximum extra bend on each finger's first joint (DIP / Distal) so fingertips hug the breast curvature cleanly.")]
        [Range(8f, 45f)] public float minDistalJointCurlDeg = 22f;
        [Range(24f, 68f)] public float maxDistalJointCurlDeg = 52f;
        [Range(12f, 40f)] public float thumbDistalJointCurlDeg = 26f;
        [Tooltip("Minimum horizontal separation from breast center X for each hand's fingers so left & right hands never touch each other (meters).")]
        [Range(0.008f, 0.035f)] public float minFingerSideGuardMeters = 0.014f;

        [Header("Opposite Breast Outward Clearance Spread (Yaw-Dominant, Prevents Inner-Hand vs Left-Breast Clipping)")]
        public bool enableOppositeBreastOutwardSpread = true;
        [Range(0f, 0.024f)] public float oppositeOutwardMeters = 0.013f;
        [Range(0f, 24f)] public float oppositeOutwardYawDeg = 19.0f;

        // Diagnostics readable by diagnostic & preview tools
        public Vector3 LastOuterPalmWorld { get; private set; }
        public Vector3 LastOuterPalmNormalWorld { get; private set; }
        public Vector3 LastInnerPalmWorld { get; private set; }
        public Vector3 LastInnerPalmNormalWorld { get; private set; }
        public Vector3 LastBreastMoundCenterWorld { get; private set; }
        public Vector3 LastBreastTipWorld { get; private set; }
        public float LastMinTipClearanceMeters { get; private set; }
        public float LastOuterPalmSkinGapMeters { get; private set; }
        public float LastInnerPalmSkinGapMeters { get; private set; }
        public float LastOuterWristUpDot { get; private set; }
        public float LastInnerWristUpDot { get; private set; }
        public float LastOuterFingerMeanGapMeters { get; private set; }
        public float LastInnerFingerMeanGapMeters { get; private set; }
        public float LastOuterThumbMinCurlDeg { get; private set; }
        public float LastInnerThumbMinCurlDeg { get; private set; }
        public float AppliedHandScale { get; private set; } = 1.0f;
        public int HandsOnlyTriangleCount { get; private set; }
        public SkinnedMeshRenderer HandsSkinnedMesh => _handsSmr;
        public IReadOnlyList<Vector3> LastFingertipTouchPointsWorld => _liveFingerTouchPts;
        public bool[] LeftHandVertexMask => _isLeftHandVert;
        public bool[] RightHandVertexMask => _isRightHandVert;
        public bool[] DorsalHandVertexMask => _isDorsalHandVert;

        private struct HandBoneRig
        {
            public bool isLeft;
            public Transform hand;
            public Transform[] indexChain;  // Proximal, Intermediate, Distal
            public Transform[] middleChain;
            public Transform[] ringChain;
            public Transform[] littleChain;
            public Transform[] thumbChain;

            public Quaternion[] indexRestRot;
            public Quaternion[] middleRestRot;
            public Quaternion[] ringRestRot;
            public Quaternion[] littleRestRot;
            public Quaternion[] thumbRestRot;

            // Cached smoothly-fitted grip rotations & breast-local clearance offset (eliminates all frame-to-frame finger twitching!)
            public Quaternion[] indexFittedRot;
            public Quaternion[] middleFittedRot;
            public Quaternion[] ringFittedRot;
            public Quaternion[] littleFittedRot;
            public Quaternion[] thumbFittedRot;
            public Vector3 fittedClearanceOffsetBreastLocal;
            public float fittedWristPitchDeg;
            public float fittedWristOutPushMeters;
            public float fittedPalmRollDeg;
            public float fittedFingerMeanGap;
            public float fittedThumbMinDeg;
            public bool hasFittedPose;

            public Vector3 fingerAxisLocal;     // Hand local axis from wrist toward middle finger
            public Vector3 palmNormalLocal;     // Hand local axis pointing OUT of inner palm skin
            public Vector3 ulnarAxisLocal;      // Hand local axis from index toward little finger
            public Vector3 palmCenterLocal;     // Palm contact center in hand local space
            public Vector3 thumbCurlAxisLocal;  // Verified inward thumb flexion axis (positive angle curls thumb TOWARD inner palm!)
            public float palmHalfThickness;     // Measured median distance from palm bone center to inner palm skin
            public float fingerHalfThickness;   // Measured average finger bone-to-skin radius
            public float handLengthMeters;      // Wrist to middle distal tip in rest pose
            public Vector3 restLocalScale;
            public List<Vector3> dorsalSampleVertsLocal; // Back-of-hand vertices to prevent deep burial
            public List<Vector3> wristSampleVertsLocal;  // Wrist / heel-of-palm vertices (prevents inner-wrist clipping on PlusXL)
            public List<Vector3>[][] fingerSkinSamplesLocal; // [5 fingers: Idx,Mid,Rng,Lit,Thm][3 bones: Prox,Inter,Dist]
            public bool valid;
        }

        private Animator _extAnimator;
        private SkinnedMeshRenderer _handsSmr;
        private Mesh _maskedHandsMesh;
        private bool[] _isLeftHandVert;
        private bool[] _isRightHandVert;
        private bool[] _isDorsalHandVert;
        private HandBoneRig _rigL;
        private HandBoneRig _rigR;

        // Calibrated target & opposite breast geometry in breast bone local space
        private bool _breastCalibrated;
        private bool _breastCalibratedIsLeft;
        private MilltinaNoBraBodyShape _breastCalibratedShape;
        private Vector3 _moundCenterLocal;
        private Vector3 _tipApexLocal;
        private Vector3 _outerSocketPosLocal;
        private Vector3 _outerSocketNormalLocal;
        private Vector3 _innerSocketPosLocal;
        private Vector3 _innerSocketNormalLocal;
        private float _breastRadiusEst = 0.068f;
        private readonly List<Vector3> _surfPosLocal = new List<Vector3>(360);
        private readonly List<Vector3> _surfNrmLocal = new List<Vector3>(360);
        private readonly List<Vector3> _oppSurfPosLocal = new List<Vector3>(260);
        private readonly List<Vector3> _oppSurfNrmLocal = new List<Vector3>(260);
        private readonly List<Vector3> _liveFingerTouchPts = new List<Vector3>(8);
        private Mesh _liveBakeTmpMesh;
        private bool _loggedDorsalDiag;
        private int _poseStepCount;

        public void ResetFittedPose()
        {
            _rigL.hasFittedPose = false;
            _rigR.hasFittedPose = false;
            _rigL.fittedWristPitchDeg = 0f;
            _rigR.fittedWristPitchDeg = 0f;
            _rigL.fittedWristOutPushMeters = 0f;
            _rigR.fittedWristOutPushMeters = 0f;
            _rigL.fittedPalmRollDeg = 0f;
            _rigR.fittedPalmRollDeg = 0f;
            _poseStepCount = 0;
        }

        public Transform[] GetAllFingerTransforms()
        {
            var list = new List<Transform>(30);
            void AddRig(ref HandBoneRig r)
            {
                if (!r.valid) return;
                Transform[][] chains = { r.indexChain, r.middleChain, r.ringChain, r.littleChain, r.thumbChain };
                for (int c = 0; c < chains.Length; c++)
                    if (chains[c] != null)
                        for (int i = 0; i < chains[c].Length; i++)
                            if (chains[c][i] != null) list.Add(chains[c][i]);
            }
            AddRig(ref _rigL);
            AddRig(ref _rigR);
            return list.ToArray();
        }

        public bool Initialize(
            SoftBodyBreastController softBody,
            SkinnedMeshRenderer bodyMesh,
            GPZOpenXRContactBridge gpzBridge,
            GameObject externalPrefabOrInstance,
            bool isInstanceAlready = false,
            bool isLeftBreast = false)
        {
            targetSoftBody = softBody;
            targetBodyMesh = bodyMesh;
            targetGpzBridge = gpzBridge;
            grabLeftBreast = isLeftBreast;

            if (externalPrefabOrInstance == null || targetSoftBody == null) return false;

            if (isInstanceAlready)
            {
                externalCharacterInstance = externalPrefabOrInstance;
            }
            else
            {
                externalCharacterInstance = Instantiate(externalPrefabOrInstance);
                externalCharacterInstance.name = "__ExternalTwoHandGrabHands";
            }

            externalCharacterInstance.transform.position = Vector3.zero;
            externalCharacterInstance.transform.rotation = Quaternion.identity;
            externalCharacterInstance.transform.localScale = Vector3.one;

            _extAnimator = externalCharacterInstance.GetComponentInChildren<Animator>(true);
            if (_extAnimator == null || !_extAnimator.isHuman)
            {
                Debug.LogError("EXT_HAND_RIG_ERROR: External character lacks a valid Humanoid Animator.");
                return false;
            }
            _extAnimator.enabled = false;

            _rigL = CalibrateHandRig(_extAnimator, true);
            _rigR = CalibrateHandRig(_extAnimator, false);
            if (!_rigL.valid || !_rigR.valid)
            {
                Debug.LogError($"EXT_HAND_RIG_ERROR: Missing hand bones (L={_rigL.valid}, R={_rigR.valid}).");
                return false;
            }

            // Uniform hand size across all 3 body variants (Cow0 reference: 12.8cm hand length -> AppliedScale = 0.601)
            float avgHandLen = 0.5f * (_rigL.handLengthMeters + _rigR.handLengthMeters);
            const float uniformTargetHandLen = 0.128f;
            AppliedHandScale = handScaleOverride > 0.05f
                ? handScaleOverride
                : Mathf.Clamp(uniformTargetHandLen / Mathf.Max(0.08f, avgHandLen), 0.55f, 1.05f);

            if (maskToHandsOnly)
            {
                BuildHandsOnlySkinnedMesh();
            }
            else
            {
                _handsSmr = externalCharacterInstance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            }

            if (_handsSmr != null)
            {
                _handsSmr.forceMatrixRecalculationPerRender = true;
                _handsSmr.updateWhenOffscreen = true;
                _handsSmr.quality = SkinQuality.Bone4;
            }

            ApplyOppositeBreastClearanceIfEnabled();
            CalibrateTargetBreastSockets(true);
            return _handsSmr != null;
        }

        public void ApplyOppositeBreastClearanceIfEnabled()
        {
            if (targetSoftBody == null) return;
            if (enableOppositeBreastOutwardSpread && (oppositeOutwardMeters > 1e-4f || oppositeOutwardYawDeg > 0.1f))
            {
                // Cow0 has a tighter breast base -> attenuate root slide so MaxStrainL stays <= 1.33x across all 3 variants!
                float cowFactor = Mathf.Lerp(0.50f, 1.0f, Mathf.Clamp01(targetSoftBody.rigTuning.breastsCowWeight / 100f));
                var spread = ExternalBreastHoldParams.CreateOutwardClearanceSpread(
                    oppositeOutwardMeters * cowFactor,
                    oppositeOutwardYawDeg * Mathf.Lerp(0.72f, 1.0f, cowFactor),
                    1.0f);
                targetSoftBody.SetExternalBreastHold(!grabLeftBreast, spread);
            }
        }

        private HandBoneRig CalibrateHandRig(Animator anim, bool isLeft)
        {
            var r = new HandBoneRig();
            r.isLeft = isLeft;
            r.hand = anim.GetBoneTransform(isLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            if (r.hand == null) return r;
            r.restLocalScale = r.hand.localScale;
            r.dorsalSampleVertsLocal = new List<Vector3>(128);
            r.wristSampleVertsLocal = new List<Vector3>(96);

            r.indexChain = GetFingerChain(anim,
                isLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal,
                isLeft ? HumanBodyBones.LeftIndexIntermediate : HumanBodyBones.RightIndexIntermediate,
                isLeft ? HumanBodyBones.LeftIndexDistal : HumanBodyBones.RightIndexDistal);
            r.middleChain = GetFingerChain(anim,
                isLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal,
                isLeft ? HumanBodyBones.LeftMiddleIntermediate : HumanBodyBones.RightMiddleIntermediate,
                isLeft ? HumanBodyBones.LeftMiddleDistal : HumanBodyBones.RightMiddleDistal);
            r.ringChain = GetFingerChain(anim,
                isLeft ? HumanBodyBones.LeftRingProximal : HumanBodyBones.RightRingProximal,
                isLeft ? HumanBodyBones.LeftRingIntermediate : HumanBodyBones.RightRingIntermediate,
                isLeft ? HumanBodyBones.LeftRingDistal : HumanBodyBones.RightRingDistal);
            r.littleChain = GetFingerChain(anim,
                isLeft ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal,
                isLeft ? HumanBodyBones.LeftLittleIntermediate : HumanBodyBones.RightLittleIntermediate,
                isLeft ? HumanBodyBones.LeftLittleDistal : HumanBodyBones.RightLittleDistal);
            r.thumbChain = GetFingerChain(anim,
                isLeft ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal,
                isLeft ? HumanBodyBones.LeftThumbIntermediate : HumanBodyBones.RightThumbIntermediate,
                isLeft ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal);

            r.indexRestRot  = CaptureLocalRots(r.indexChain);
            r.middleRestRot = CaptureLocalRots(r.middleChain);
            r.ringRestRot   = CaptureLocalRots(r.ringChain);
            r.littleRestRot = CaptureLocalRots(r.littleChain);
            r.thumbRestRot  = CaptureLocalRots(r.thumbChain);

            Transform midP = r.middleChain[0];
            Transform idxP = r.indexChain[0];
            Transform litP = r.littleChain[0];
            Transform midD = r.middleChain[2] ?? r.middleChain[1] ?? midP;

            if (midP == null || idxP == null || litP == null) return r;

            Vector3 fLocal = r.hand.InverseTransformPoint(midP.position);
            r.fingerAxisLocal = fLocal.sqrMagnitude > 1e-6f ? fLocal.normalized : Vector3.up;

            Vector3 uRaw = r.hand.InverseTransformPoint(litP.position) - r.hand.InverseTransformPoint(idxP.position);
            Vector3 uProj = Vector3.ProjectOnPlane(uRaw, r.fingerAxisLocal);
            r.ulnarAxisLocal = uProj.sqrMagnitude > 1e-6f ? uProj.normalized : Vector3.back;

            // Exact anatomical inner-palm normal in Unity left-handed coords:
            //   Left hand:  +Cross(finger, ulnar) points OUT of the inner palm!
            //   Right hand: -Cross(finger, ulnar) points OUT of the inner palm!
            Vector3 pNrm = Vector3.Cross(r.fingerAxisLocal, r.ulnarAxisLocal).normalized;
            if (!isLeft) pNrm = -pNrm;
            r.palmNormalLocal = pNrm;

            r.palmCenterLocal = fLocal * 0.54f;
            float wristToKnuckle = Vector3.Distance(r.hand.position, midP.position);
            float wristToTip = midD != null ? Vector3.Distance(r.hand.position, midD.position) * 1.16f : wristToKnuckle * 2.0f;
            r.handLengthMeters = Mathf.Max(0.10f, wristToTip);
            r.palmHalfThickness = Mathf.Clamp(wristToKnuckle * 0.12f, 0.008f, 0.015f);
            r.fingerHalfThickness = Mathf.Clamp(wristToKnuckle * 0.095f, 0.0065f, 0.0115f);

            // Calibrate verified anatomical thumb inward-flexion axis:
            // +angle MUST move ThumbDistal TOWARD inner palm (+palmNormalLocal) & across palm (+ulnarAxisLocal)!
            Vector3 thCurl = Vector3.Cross(r.fingerAxisLocal, r.palmNormalLocal).normalized;
            if (r.thumbChain[0] != null && r.thumbChain[1] != null)
            {
                Vector3 t0 = r.hand.InverseTransformPoint(r.thumbChain[0].position);
                Vector3 t1 = r.hand.InverseTransformPoint(r.thumbChain[1].position);
                Vector3 tDir = (t1 - t0).normalized;
                // Desired curl target direction: toward inner palm & gently across toward ulnar side
                Vector3 inwardTarget = (r.palmNormalLocal * 0.80f + r.ulnarAxisLocal * 0.45f).normalized;
                Vector3 cand = Vector3.Cross(tDir, inwardTarget);
                if (cand.sqrMagnitude > 1e-4f)
                {
                    cand.Normalize();
                    // Verify sign: rotating tDir by +20 deg around cand MUST increase dot with inwardTarget!
                    Vector3 testRot = Quaternion.AngleAxis(20f, cand) * tDir;
                    if (Vector3.Dot(testRot - tDir, inwardTarget) < 0f) cand = -cand;
                    thCurl = cand;
                }
            }
            r.thumbCurlAxisLocal = thCurl;
            r.valid = true;

            Debug.Log(
                $"EXT_HAND_CALIB[{(isLeft ? "L" : "R")}]: HandPosW={r.hand.position:F3} LossyScale={r.hand.lossyScale:F2} HandLen={r.handLengthMeters * 100f:F1}cm " +
                $"PalmNrmW={r.hand.TransformDirection(r.palmNormalLocal).normalized:F2} FingerW={r.hand.TransformDirection(r.fingerAxisLocal).normalized:F2} UlnarW={r.hand.TransformDirection(r.ulnarAxisLocal).normalized:F2} " +
                $"ThumbPosRelW={(r.thumbChain[0] != null ? (r.thumbChain[0].position - r.hand.position) : Vector3.zero):F3}");
            return r;
        }

        private void BuildHandsOnlySkinnedMesh()
        {
            var smrs = externalCharacterInstance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            SkinnedMeshRenderer mainSmr = null;
            int bestVerts = -1;
            foreach (var s in smrs)
            {
                if (s == null || s.sharedMesh == null) continue;
                if (s.sharedMesh.vertexCount > bestVerts)
                {
                    bestVerts = s.sharedMesh.vertexCount;
                    mainSmr = s;
                }
            }
            if (mainSmr == null) return;

            foreach (var s in smrs)
            {
                if (s != mainSmr) s.enabled = false;
            }
            _handsSmr = mainSmr;

            Mesh src = mainSmr.sharedMesh;
            Transform[] bones = mainSmr.bones;
            var leftHandSet = new HashSet<int>();
            var rightHandSet = new HashSet<int>();
            var tL = new HashSet<Transform>(_rigL.hand.GetComponentsInChildren<Transform>(true));
            var tR = new HashSet<Transform>(_rigR.hand.GetComponentsInChildren<Transform>(true));
            int leftHandBoneIdx = -1, rightHandBoneIdx = -1;

            for (int bi = 0; bi < bones.Length; bi++)
            {
                if (bones[bi] == null) continue;
                if (bones[bi] == _rigL.hand) leftHandBoneIdx = bi;
                if (bones[bi] == _rigR.hand) rightHandBoneIdx = bi;
                if (tL.Contains(bones[bi])) leftHandSet.Add(bi);
                if (tR.Contains(bones[bi])) rightHandSet.Add(bi);
            }

            // BakeMesh(mesh, false) outputs world-meter vertices in mainSmr's unscaled pos/rot frame!
            var tmpRest = new Mesh();
            bool prevOff = mainSmr.updateWhenOffscreen;
            bool prevForce = mainSmr.forceMatrixRecalculationPerRender;
            mainSmr.updateWhenOffscreen = true;
            mainSmr.forceMatrixRecalculationPerRender = true;
            mainSmr.BakeMesh(tmpRest, false);
            mainSmr.updateWhenOffscreen = prevOff;
            mainSmr.forceMatrixRecalculationPerRender = prevForce;
            var restVerts = tmpRest.vertices;
            Vector3 smrPos = mainSmr.transform.position;
            Quaternion smrRot = mainSmr.transform.rotation;
            Vector3 palmCenWL = _rigL.hand.TransformPoint(_rigL.palmCenterLocal);
            Vector3 palmNrmWL = _rigL.hand.TransformDirection(_rigL.palmNormalLocal).normalized;
            Vector3 fingerAxWL = _rigL.hand.TransformDirection(_rigL.fingerAxisLocal).normalized;
            Vector3 palmCenWR = _rigR.hand.TransformPoint(_rigR.palmCenterLocal);
            Vector3 palmNrmWR = _rigR.hand.TransformDirection(_rigR.palmNormalLocal).normalized;
            Vector3 fingerAxWR = _rigR.hand.TransformDirection(_rigR.fingerAxisLocal).normalized;

            BoneWeight[] srcBws = src.boneWeights;
            int vCount = src.vertexCount;
            _isLeftHandVert = new bool[vCount];
            _isRightHandVert = new bool[vCount];
            _isDorsalHandVert = new bool[vCount];
            var newBws = new BoneWeight[vCount];
            var rawDorsalL = new List<Vector3>(256);
            var rawDorsalR = new List<Vector3>(256);
            var rawWristL = new List<Vector3>(256);
            var rawWristR = new List<Vector3>(256);
            var centerThickL = new List<float>(64);
            var centerThickR = new List<float>(64);

            for (int vi = 0; vi < vCount; vi++)
            {
                BoneWeight bw = srcBws[vi];
                float wL = (leftHandSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                         + (leftHandSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                         + (leftHandSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                         + (leftHandSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                float wR = (rightHandSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                         + (rightHandSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                         + (rightHandSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                         + (rightHandSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);

                float wHandOnlyL = (bw.boneIndex0 == leftHandBoneIdx ? bw.weight0 : 0f)
                                 + (bw.boneIndex1 == leftHandBoneIdx ? bw.weight1 : 0f)
                                 + (bw.boneIndex2 == leftHandBoneIdx ? bw.weight2 : 0f)
                                 + (bw.boneIndex3 == leftHandBoneIdx ? bw.weight3 : 0f);
                float wHandOnlyR = (bw.boneIndex0 == rightHandBoneIdx ? bw.weight0 : 0f)
                                 + (bw.boneIndex1 == rightHandBoneIdx ? bw.weight1 : 0f)
                                 + (bw.boneIndex2 == rightHandBoneIdx ? bw.weight2 : 0f)
                                 + (bw.boneIndex3 == rightHandBoneIdx ? bw.weight3 : 0f);

                if (wL >= 0.45f)
                {
                    _isLeftHandVert[vi] = true;
                    newBws[vi] = RemapNonHandWeightsToBone(bw, leftHandSet, leftHandBoneIdx);
                    if (vi < restVerts.Length)
                    {
                        Vector3 wp = smrPos + smrRot * restVerts[vi];
                        Vector3 relW = wp - palmCenWL;
                        float dN = Vector3.Dot(relW, palmNrmWL);
                        float dF = Vector3.Dot(relW, fingerAxWL);
                        float latDist = (relW - palmNrmWL * dN).magnitude;
                        if (wHandOnlyL >= 0.45f && latDist < 0.022f && dN > 0.002f && dN < 0.026f)
                            centerThickL.Add(dN);
                        if (wHandOnlyL >= 0.35f && dN < -0.002f)
                        {
                            _isDorsalHandVert[vi] = true;
                            rawDorsalL.Add(_rigL.hand.InverseTransformPoint(wp));
                        }
                        if (wHandOnlyL >= 0.35f && dF < -0.024f)
                        {
                            rawWristL.Add(_rigL.hand.InverseTransformPoint(wp));
                        }
                    }
                }
                else if (wR >= 0.45f)
                {
                    _isRightHandVert[vi] = true;
                    newBws[vi] = RemapNonHandWeightsToBone(bw, rightHandSet, rightHandBoneIdx);
                    if (vi < restVerts.Length)
                    {
                        Vector3 wp = smrPos + smrRot * restVerts[vi];
                        Vector3 relW = wp - palmCenWR;
                        float dN = Vector3.Dot(relW, palmNrmWR);
                        float dF = Vector3.Dot(relW, fingerAxWR);
                        float latDist = (relW - palmNrmWR * dN).magnitude;
                        if (wHandOnlyR >= 0.45f && latDist < 0.022f && dN > 0.002f && dN < 0.026f)
                            centerThickR.Add(dN);
                        if (wHandOnlyR >= 0.35f && dN < -0.002f)
                        {
                            _isDorsalHandVert[vi] = true;
                            rawDorsalR.Add(_rigR.hand.InverseTransformPoint(wp));
                        }
                        if (wHandOnlyR >= 0.35f && dF < -0.024f)
                        {
                            rawWristR.Add(_rigR.hand.InverseTransformPoint(wp));
                        }
                    }
                }
                else
                {
                    newBws[vi] = bw;
                }
            }
            CaptureFingerSkinSamples(ref _rigL, bones, srcBws, restVerts, smrPos, smrRot);
            CaptureFingerSkinSamples(ref _rigR, bones, srcBws, restVerts, smrPos, smrRot);
            DestroyImmediate(tmpRest);

            // Use MEDIAN true center palm thickness (~10-14mm, NOT the 31mm thumb-base bulge!) so palm sits 0mm flush with ZERO air gap!
            if (centerThickL.Count >= 3)
            {
                centerThickL.Sort();
                _rigL.palmHalfThickness = Mathf.Clamp(centerThickL[centerThickL.Count / 2], 0.007f, 0.016f);
            }
            if (centerThickR.Count >= 3)
            {
                centerThickR.Sort();
                _rigR.palmHalfThickness = Mathf.Clamp(centerThickR[centerThickR.Count / 2], 0.007f, 0.016f);
            }
            DownsampleInto(rawDorsalL, _rigL.dorsalSampleVertsLocal, 120);
            DownsampleInto(rawDorsalR, _rigR.dorsalSampleVertsLocal, 120);
            DownsampleInto(rawWristL, _rigL.wristSampleVertsLocal, 80);
            DownsampleInto(rawWristR, _rigR.wristSampleVertsLocal, 80);

            _maskedHandsMesh = Instantiate(src);
            _maskedHandsMesh.name = src.name + "_HandsOnly";
            _maskedHandsMesh.boneWeights = newBws;

            int keptTris = 0;
            for (int sub = 0; sub < _maskedHandsMesh.subMeshCount; sub++)
            {
                int[] tris = _maskedHandsMesh.GetTriangles(sub);
                var filtered = new List<int>(tris.Length / 4);
                for (int ti = 0; ti < tris.Length; ti += 3)
                {
                    int a = tris[ti], b = tris[ti + 1], c = tris[ti + 2];
                    bool allL = _isLeftHandVert[a] && _isLeftHandVert[b] && _isLeftHandVert[c];
                    bool allR = _isRightHandVert[a] && _isRightHandVert[b] && _isRightHandVert[c];
                    if (allL || allR)
                    {
                        filtered.Add(a);
                        filtered.Add(b);
                        filtered.Add(c);
                        keptTris++;
                    }
                }
                _maskedHandsMesh.SetTriangles(filtered, sub);
            }
            _maskedHandsMesh.RecalculateBounds();
            mainSmr.sharedMesh = _maskedHandsMesh;
            HandsOnlyTriangleCount = keptTris;
            Debug.Log(
                $"EXT_HAND_MASK: KeptTris={keptTris} AppliedScale={AppliedHandScale:F3} " +
                $"MedianPalmThick=({_rigL.palmHalfThickness * 1000f:F1},{_rigR.palmHalfThickness * 1000f:F1})mm " +
                $"CenterSamples=({centerThickL.Count},{centerThickR.Count})");
        }

        private static void DownsampleInto(List<Vector3> src, List<Vector3> dst, int maxCount)
        {
            dst.Clear();
            if (src.Count == 0) return;
            int step = Mathf.Max(1, src.Count / Mathf.Max(1, maxCount));
            for (int i = 0; i < src.Count; i += step) dst.Add(src[i]);
        }

        private static void CaptureFingerSkinSamples(
            ref HandBoneRig rig,
            Transform[] bones,
            BoneWeight[] bws,
            Vector3[] restVerts,
            Vector3 smrPos,
            Quaternion smrRot)
        {
            rig.fingerSkinSamplesLocal = new List<Vector3>[5][];
            Transform[][] chains = { rig.indexChain, rig.middleChain, rig.ringChain, rig.littleChain, rig.thumbChain };
            var boneIdxMap = new Dictionary<Transform, int>(bones.Length);
            for (int bi = 0; bi < bones.Length; bi++)
                if (bones[bi] != null && !boneIdxMap.ContainsKey(bones[bi])) boneIdxMap[bones[bi]] = bi;

            for (int fi = 0; fi < 5; fi++)
            {
                rig.fingerSkinSamplesLocal[fi] = new List<Vector3>[3];
                var ch = chains[fi];
                for (int ji = 0; ji < 3; ji++)
                {
                    var dst = new List<Vector3>(16);
                    rig.fingerSkinSamplesLocal[fi][ji] = dst;
                    if (ch == null || ji >= ch.Length || ch[ji] == null) continue;
                    if (!boneIdxMap.TryGetValue(ch[ji], out int targetBi)) continue;
                    var raw = new List<Vector3>(64);
                    for (int vi = 0; vi < restVerts.Length && vi < bws.Length; vi++)
                    {
                        var bw = bws[vi];
                        float w = (bw.boneIndex0 == targetBi ? bw.weight0 : 0f)
                                + (bw.boneIndex1 == targetBi ? bw.weight1 : 0f)
                                + (bw.boneIndex2 == targetBi ? bw.weight2 : 0f)
                                + (bw.boneIndex3 == targetBi ? bw.weight3 : 0f);
                        if (w >= 0.45f)
                        {
                            Vector3 wp = smrPos + smrRot * restVerts[vi];
                            raw.Add(ch[ji].InverseTransformPoint(wp));
                        }
                    }
                    DownsampleInto(raw, dst, 36);
                }
            }
        }

        private static BoneWeight RemapNonHandWeightsToBone(BoneWeight bw, HashSet<int> allowedSet, int fallbackHandIdx)
        {
            int[] idx = { bw.boneIndex0, bw.boneIndex1, bw.boneIndex2, bw.boneIndex3 };
            float[] wt = { bw.weight0, bw.weight1, bw.weight2, bw.weight3 };
            float remappedToHand = 0f;
            for (int k = 0; k < 4; k++)
            {
                if (wt[k] <= 0f) continue;
                if (!allowedSet.Contains(idx[k]))
                {
                    remappedToHand += wt[k];
                    wt[k] = 0f;
                    idx[k] = fallbackHandIdx >= 0 ? fallbackHandIdx : idx[k];
                }
            }
            if (remappedToHand > 0f && fallbackHandIdx >= 0)
            {
                bool merged = false;
                for (int k = 0; k < 4; k++)
                {
                    if (idx[k] == fallbackHandIdx && wt[k] > 0f) { wt[k] += remappedToHand; merged = true; break; }
                }
                if (!merged)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        if (wt[k] <= 0f) { idx[k] = fallbackHandIdx; wt[k] = remappedToHand; merged = true; break; }
                    }
                }
            }
            float sum = wt[0] + wt[1] + wt[2] + wt[3];
            if (sum > 1e-6f)
            {
                float inv = 1f / sum;
                wt[0] *= inv; wt[1] *= inv; wt[2] *= inv; wt[3] *= inv;
            }
            return new BoneWeight
            {
                boneIndex0 = idx[0], weight0 = wt[0],
                boneIndex1 = idx[1], weight1 = wt[1],
                boneIndex2 = idx[2], weight2 = wt[2],
                boneIndex3 = idx[3], weight3 = wt[3]
            };
        }

        private bool IsPlusXLVariant()
        {
            return targetSoftBody != null && targetSoftBody.bodyShape == MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL;
        }

        /// <summary>
        /// Calibrates lateral deep-side ("側面・奥側") outer &amp; inner hand sockets, breast tip apex, AND dense exact
        /// (pos, normal) surface maps for BOTH the grabbed breast and the opposite breast directly from Milltina's mesh.
        /// </summary>
        public void CalibrateTargetBreastSockets(bool force = false, bool preserveFittedState = false)
        {
            if (targetSoftBody == null || targetSoftBody.chestBone == null) return;
            Transform b = grabLeftBreast ? targetSoftBody.breastLeft : targetSoftBody.breastRight;
            Transform bOther = grabLeftBreast ? targetSoftBody.breastRight : targetSoftBody.breastLeft;
            if (b == null || bOther == null) return;

            if (_breastCalibrated && !force && _breastCalibratedIsLeft == grabLeftBreast && _breastCalibratedShape == targetSoftBody.bodyShape)
                return;

            bool isPlusXL = IsPlusXLVariant();
            Transform chest = targetSoftBody.chestBone;
            float outSign = grabLeftBreast ? -1f : 1f;
            float rad = Mathf.Max(0.045f, targetSoftBody.rigTuning.collisionRadius);
            float len = Mathf.Max(0.10f, targetSoftBody.rigTuning.springLength);
            _breastRadiusEst = rad;

            Vector3 bPosChest = chest.InverseTransformPoint(b.position);
            Vector3 moundChest = bPosChest + new Vector3(outSign * rad * 0.12f, -rad * 0.12f, len * 0.36f);
            Vector3 tipChest = moundChest + new Vector3(0f, 0f, rad * 1.05f);
            // Mid-flank lateral sockets ("側面側・奥側" on the widest belly of Breast_R, ~60mm clear of the front tip!):
            //   Avoids the narrow concave sternum root behind the breast (which caused dorsal burial & Breast_L clipping)
            //   while keeping wide lateral separation (H2HMin >= 25mm) and full breast-curve finger cling!
            //   On PlusXL, align innerDir slightly back (-0.06 Z) to hit the true widest inner belly instead of the tapering front slope.
            Vector3 outerDirChest = new Vector3(outSign * 0.98f, +0.02f, -0.06f).normalized;
            Vector3 innerDirChest = isPlusXL
                ? new Vector3(-outSign * 0.97f, -0.03f, +0.16f).normalized
                : new Vector3(-outSign * 0.98f, -0.04f, +0.04f).normalized;
            Vector3 outerPosChest = moundChest + outerDirChest * rad;
            Vector3 innerPosChest = moundChest + innerDirChest * rad;

            _surfPosLocal.Clear();
            _surfNrmLocal.Clear();
            _oppSurfPosLocal.Clear();
            _oppSurfNrmLocal.Clear();

            if (targetBodyMesh != null && targetBodyMesh.sharedMesh != null)
            {
                var mesh = targetBodyMesh.sharedMesh;
                var bones = targetBodyMesh.bones;
                var bws = mesh.boneWeights;
                var sideSet = new HashSet<int>();
                var otherSet = new HashSet<int>();
                var tSide = new HashSet<Transform>(b.GetComponentsInChildren<Transform>(true));
                var tOther = new HashSet<Transform>(bOther.GetComponentsInChildren<Transform>(true));
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] == null) continue;
                    if (tSide.Contains(bones[bi])) sideSet.Add(bi);
                    else if (tOther.Contains(bones[bi])) otherSet.Add(bi);
                }

                var tmpBake = new Mesh();
                bool prevOff = targetBodyMesh.updateWhenOffscreen;
                bool prevForce = targetBodyMesh.forceMatrixRecalculationPerRender;
                targetBodyMesh.updateWhenOffscreen = true;
                targetBodyMesh.forceMatrixRecalculationPerRender = true;
                targetBodyMesh.BakeMesh(tmpBake, false);
                targetBodyMesh.updateWhenOffscreen = prevOff;
                targetBodyMesh.forceMatrixRecalculationPerRender = prevForce;
                tmpBake.RecalculateNormals();

                var verts = tmpBake.vertices;
                var norms = tmpBake.normals;
                Vector3 bSmrPos = targetBodyMesh.transform.position;
                Quaternion bSmrRot = targetBodyMesh.transform.rotation;
                var sidePtsChest = new List<Vector3>(1024);
                var sidePosLoc = new List<Vector3>(1024);
                var sideNrmLoc = new List<Vector3>(1024);
                var oppPosLoc = new List<Vector3>(1024);
                var oppNrmLoc = new List<Vector3>(1024);
                Vector3 cMin = new Vector3(999f, 999f, 999f);
                Vector3 cMax = new Vector3(-999f, -999f, -999f);
                float maxTipZ = -999f;

                for (int i = 0; i < verts.Length && i < bws.Length; i++)
                {
                    var bw = bws[i];
                    float wS = (sideSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                             + (sideSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                             + (sideSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                             + (sideSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wO = (otherSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                             + (otherSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                             + (otherSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                             + (otherSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);

                    Vector3 wp = bSmrPos + bSmrRot * verts[i];
                    Vector3 wn = (bSmrRot * norms[i]).normalized;
                    if (wO >= 0.30f && wS < 0.08f)
                    {
                        oppPosLoc.Add(bOther.InverseTransformPoint(wp));
                        oppNrmLoc.Add(bOther.InverseTransformDirection(wn).normalized);
                    }
                    if (wS < 0.30f || wO >= 0.08f) continue;

                    Vector3 cp = chest.InverseTransformPoint(wp);
                    if (cp.x * outSign < 0.004f) continue;
                    sidePtsChest.Add(cp);
                    sidePosLoc.Add(b.InverseTransformPoint(wp));
                    sideNrmLoc.Add(b.InverseTransformDirection(wn).normalized);
                    cMin = Vector3.Min(cMin, cp);
                    cMax = Vector3.Max(cMax, cp);
                    if (cp.z > maxTipZ)
                    {
                        maxTipZ = cp.z;
                        tipChest = cp;
                    }
                }
                DestroyImmediate(tmpBake);

                if (oppPosLoc.Count >= 16)
                {
                    int oStep = Mathf.Max(1, oppPosLoc.Count / 240);
                    for (int i = 0; i < oppPosLoc.Count; i += oStep)
                    {
                        _oppSurfPosLocal.Add(oppPosLoc[i]);
                        _oppSurfNrmLocal.Add(oppNrmLoc[i]);
                    }
                }

                if (sidePtsChest.Count >= 32)
                {
                    float depthZ = cMax.z - cMin.z;
                    float gripZ = Mathf.Clamp(
                        Mathf.Lerp(cMin.z, cMax.z, 0.58f) - grabBackDepthMeters * 0.30f,
                        cMin.z + 0.030f,
                        cMax.z - Mathf.Max(0.034f, depthZ * 0.30f));
                    moundChest = new Vector3(
                        0.5f * (cMin.x + cMax.x),
                        Mathf.Lerp(cMin.y, cMax.y, 0.50f),
                        gripZ);
                    _breastRadiusEst = Mathf.Clamp(0.5f * (cMax.x - cMin.x), 0.048f, 0.098f);

                    Vector3 SampleBackFlank(Vector3 dirChest, float minMidAbsX, float minAllowedZ = -999f)
                    {
                        float bestProj = -999f;
                        Vector3 bestP = moundChest + dirChest * _breastRadiusEst;
                        bool found = false;
                        float maxAllowedZ = tipChest.z - Mathf.Max(0.026f, depthZ * 0.24f);
                        for (int i = 0; i < sidePtsChest.Count; i++)
                        {
                            Vector3 p = sidePtsChest[i];
                            if (p.x * outSign < minMidAbsX || p.z > maxAllowedZ || p.z < minAllowedZ) continue;
                            Vector3 d = p - moundChest;
                            float mag = d.magnitude;
                            if (mag < 0.02f) continue;
                            float cosA = Vector3.Dot(d / mag, dirChest);
                            if (cosA < 0.78f) continue;
                            float proj = Vector3.Dot(d, dirChest);
                            if (proj > bestProj)
                            {
                                bestProj = proj;
                                bestP = p;
                                found = true;
                            }
                        }
                        return found ? bestP : (moundChest + dirChest * _breastRadiusEst);
                    }

                    // On PlusXL, keep both flanks forward of gripZ-18mm so fingertips stay ON the breast belly instead of trailing behind the chest wall!
                    float xlMinFlankZ = isPlusXL ? (gripZ - 0.018f) : -999f;
                    outerPosChest = SampleBackFlank(outerDirChest, 0.016f, xlMinFlankZ);
                    innerPosChest = SampleBackFlank(innerDirChest, 0.008f, xlMinFlankZ);

                    // Outward normals strictly on lateral-lower-back flanks (negative Z protects breast tip from GPZ_Squish!)
                    Vector3 rawOutN = (outerPosChest - moundChest).normalized;
                    if (isPlusXL)
                    {
                        // On PlusXL's wider curved surface, blend with the live local mesh normal so the palm sits truly tangent!
                        Vector3 meshOutN = Vector3.zero;
                        int cntOut = 0;
                        for (int i = 0; i < sidePtsChest.Count; i++)
                        {
                            if ((sidePtsChest[i] - outerPosChest).sqrMagnitude < 0.022f * 0.022f)
                            {
                                meshOutN += chest.InverseTransformDirection(b.TransformDirection(sideNrmLoc[i])).normalized;
                                cntOut++;
                            }
                        }
                        if (cntOut > 0 && meshOutN.sqrMagnitude > 1e-4f)
                            rawOutN = Vector3.Slerp(rawOutN, meshOutN.normalized, 0.70f).normalized;
                    }
                    if (rawOutN.z > -0.10f) rawOutN = new Vector3(rawOutN.x, rawOutN.y, -0.14f).normalized;
                    outerDirChest = rawOutN;

                    Vector3 rawInN = (innerPosChest - moundChest).normalized;
                    if (isPlusXL)
                    {
                        Vector3 meshInN = Vector3.zero;
                        int cntIn = 0;
                        for (int i = 0; i < sidePtsChest.Count; i++)
                        {
                            if ((sidePtsChest[i] - innerPosChest).sqrMagnitude < 0.022f * 0.022f)
                            {
                                meshInN += chest.InverseTransformDirection(b.TransformDirection(sideNrmLoc[i])).normalized;
                                cntIn++;
                            }
                        }
                        if (cntIn > 0 && meshInN.sqrMagnitude > 1e-4f)
                            rawInN = Vector3.Slerp(rawInN, meshInN.normalized, 0.70f).normalized;
                    }
                    if (rawInN.z > -0.10f) rawInN = new Vector3(rawInN.x, rawInN.y, -0.14f).normalized;
                    innerDirChest = rawInN;

                    int step = Mathf.Max(1, sidePosLoc.Count / 340);
                    for (int i = 0; i < sidePosLoc.Count; i += step)
                    {
                        _surfPosLocal.Add(sidePosLoc[i]);
                        _surfNrmLocal.Add(sideNrmLoc[i]);
                    }
                }
            }

            _moundCenterLocal       = b.InverseTransformPoint(chest.TransformPoint(moundChest));
            _tipApexLocal           = b.InverseTransformPoint(chest.TransformPoint(tipChest));
            _outerSocketPosLocal    = b.InverseTransformPoint(chest.TransformPoint(outerPosChest));
            _outerSocketNormalLocal = b.InverseTransformDirection(chest.TransformDirection(outerDirChest)).normalized;
            _innerSocketPosLocal    = b.InverseTransformPoint(chest.TransformPoint(innerPosChest));
            _innerSocketNormalLocal = b.InverseTransformDirection(chest.TransformDirection(innerDirChest)).normalized;

            _breastCalibrated = true;
            _breastCalibratedIsLeft = grabLeftBreast;
            _breastCalibratedShape = targetSoftBody.bodyShape;
            if (!preserveFittedState) ResetFittedPose();
        }

        private float EvaluateBreastSignedDistWorld(Transform breastBone, Vector3 queryWorld, out Vector3 outwardDirWorld)
        {
            if (_surfPosLocal.Count == 0)
            {
                Vector3 moundWorld = breastBone.TransformPoint(_moundCenterLocal);
                Vector3 diff = queryWorld - moundWorld;
                float r = diff.magnitude;
                outwardDirWorld = r > 1e-5f ? (diff / r) : Vector3.up;
                return r - _breastRadiusEst;
            }

            Vector3 qLocal = breastBone.InverseTransformPoint(queryWorld);
            float bestSq = float.MaxValue;
            int bestIdx = 0;
            for (int i = 0; i < _surfPosLocal.Count; i++)
            {
                float sq = (qLocal - _surfPosLocal[i]).sqrMagnitude;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    bestIdx = i;
                }
            }

            // Smooth inverse-distance-squared blend across local neighborhood around nearest surface point
            // (eliminates discrete vertex-hopping discontinuities!)
            float radiusSq = Mathf.Max(bestSq * 2.25f, 0.00018f);
            Vector3 avgPosLoc = Vector3.zero;
            Vector3 avgNrmLoc = Vector3.zero;
            float wSum = 0f;
            for (int i = 0; i < _surfPosLocal.Count; i++)
            {
                float sq = (qLocal - _surfPosLocal[i]).sqrMagnitude;
                if (sq > radiusSq) continue;
                float w = 1f / (sq + 1e-5f);
                avgPosLoc += _surfPosLocal[i] * w;
                avgNrmLoc += _surfNrmLocal[i] * w;
                wSum += w;
            }

            Vector3 surfPtLoc = wSum > 1e-4f ? (avgPosLoc / wSum) : _surfPosLocal[bestIdx];
            Vector3 surfNrmLoc = (wSum > 1e-4f && avgNrmLoc.sqrMagnitude > 1e-6f) ? avgNrmLoc.normalized : _surfNrmLocal[bestIdx];

            Vector3 surfPtW = breastBone.TransformPoint(surfPtLoc);
            Vector3 surfNrmW = breastBone.TransformDirection(surfNrmLoc).normalized;
            outwardDirWorld = surfNrmW;
            return Vector3.Dot(queryWorld - surfPtW, surfNrmW);
        }

        private float EvaluateOppBreastSignedDistWorld(Transform oppBreast, Vector3 queryWorld)
        {
            if (_oppSurfPosLocal.Count == 0 || oppBreast == null) return 0.16f;
            Vector3 qLocal = oppBreast.InverseTransformPoint(queryWorld);
            int bestIdx = 0;
            float bestSq = float.MaxValue;
            for (int i = 0; i < _oppSurfPosLocal.Count; i++)
            {
                float sq = (qLocal - _oppSurfPosLocal[i]).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; bestIdx = i; }
            }
            if (bestSq > 0.045f * 0.045f) return Mathf.Sqrt(bestSq);
            Vector3 surfPtW = oppBreast.TransformPoint(_oppSurfPosLocal[bestIdx]);
            Vector3 surfNrmW = oppBreast.TransformDirection(_oppSurfNrmLocal[bestIdx]).normalized;
            return Vector3.Dot(queryWorld - surfPtW, surfNrmW);
        }

        /// <summary>
        /// Deterministic per-frame pose step: call RIGHT AFTER SoftBodyBreastController.StepSoftBody(dt)
        /// and RIGHT BEFORE GPZOpenXRContactBridge.ApplyGPZContactsToRenderer()!
        /// </summary>
        public void StepHandsPose()
        {
            if (targetSoftBody == null || targetSoftBody.chestBone == null || !_rigL.valid || !_rigR.valid) return;
            Transform b = grabLeftBreast ? targetSoftBody.breastLeft : targetSoftBody.breastRight;
            Transform bOther = grabLeftBreast ? targetSoftBody.breastRight : targetSoftBody.breastLeft;
            if (b == null) return;

            ApplyOppositeBreastClearanceIfEnabled();
            _poseStepCount++;
            bool isPlusXL = IsPlusXLVariant();
            bool useExactSkinFit = isPlusXL || useExactSkinFingerConformAllVariants;
            // Re-calibrate sockets & surface SDF directly from the LIVE settled Kneel+Grab breast mesh at warmup frame 12
            // so the breast contour proxy matches live skin to 0.0mm (eliminates floating fingers on Cow100/Cow0/PlusXL!).
            if (useExactSkinFit && _poseStepCount == 12)
            {
                CalibrateTargetBreastSockets(true, preserveFittedState: true);
            }
            else
            {
                CalibrateTargetBreastSockets(false);
            }

            Transform chest = targetSoftBody.chestBone;
            float outSign = grabLeftBreast ? -1f : 1f;

            Vector3 moundW = b.TransformPoint(_moundCenterLocal);
            Vector3 tipW   = b.TransformPoint(_tipApexLocal);

            Vector3 outerSurfW = b.TransformPoint(_outerSocketPosLocal);
            Vector3 outerNrmW  = b.TransformDirection(_outerSocketNormalLocal).normalized;
            Vector3 innerSurfW = b.TransformPoint(_innerSocketPosLocal);
            Vector3 innerNrmW  = b.TransformDirection(_innerSocketNormalLocal).normalized;

            ref HandBoneRig outerRig = ref (grabLeftBreast ? ref _rigR : ref _rigL);
            ref HandBoneRig innerRig = ref (grabLeftBreast ? ref _rigL : ref _rigR);

            // Diagonally-UPWARD wrist cut (~45 deg diagonal: WristUp ~ 0.72..0.82):
            //   Fingers sweep diagonally DOWN & BACK along the widest lateral sides of Breast_R,
            //   clinging flush to the skin while keeping BOTH hands wide apart (H2HMin >= 25mm)!
            Vector3 outerFingerHintW = ( outSign * 0.06f * chest.right - 0.76f * chest.up - 0.64f * chest.forward).normalized;
            Vector3 innerFingerHintW = (-outSign * 0.06f * chest.right - 0.76f * chest.up - 0.64f * chest.forward).normalized;

            // Solve exact smooth finger/thumb drape & clearance offsets on the settled breast contour (during warmup),
            // then HOLD those fitted local rotations & breast-local clearance offsets so fingers NEVER twitch frame-to-frame!
            bool shouldSolveFit = !outerRig.hasFittedPose || !innerRig.hasFittedPose || _poseStepCount == 12;

            PoseSingleCuppingHand(
                ref outerRig, b, outerSurfW, outerNrmW, outerFingerHintW, chest, moundW, outSign, +1f, shouldSolveFit,
                out Vector3 liveOuterPalmW, out Vector3 liveOuterPalmNrmW, out float outerWristUpDot,
                out float outerFingerGap, out float outerThumbMinDeg);

            PoseSingleCuppingHand(
                ref innerRig, b, innerSurfW, innerNrmW, innerFingerHintW, chest, moundW, outSign, -1f, shouldSolveFit,
                out Vector3 liveInnerPalmW, out Vector3 liveInnerPalmNrmW, out float innerWristUpDot,
                out float innerFingerGap, out float innerThumbMinDeg);

            if (shouldSolveFit)
            {
                Vector3 outerPosBefore = outerRig.hand.position;
                Vector3 innerPosBefore = innerRig.hand.position;

                // Strictly bounded anti-burial & opposite-breast clearance pass on settled breast contour
                ResolveHandClearances(b, bOther, outerNrmW, innerNrmW, ref outerRig, ref innerRig, chest, outSign);

                // Final fine-resolution smooth finger & thumb cling pass right after clearance offset, then cache & lock!
                outerFingerGap = ReconformFingersAndThumb(b, ref outerRig, chest, moundW, outSign, +1f, out outerThumbMinDeg);
                innerFingerGap = ReconformFingersAndThumb(b, ref innerRig, chest, moundW, outSign, -1f, out innerThumbMinDeg);

                if (isPlusXL)
                {
                    // Second pass on PlusXL catches any dorsal/opp-breast shift after final finger curl!
                    ResolveHandClearances(b, bOther, outerNrmW, innerNrmW, ref outerRig, ref innerRig, chest, outSign);
                    outerFingerGap = ReconformFingersAndThumb(b, ref outerRig, chest, moundW, outSign, +1f, out outerThumbMinDeg);
                    innerFingerGap = ReconformFingersAndThumb(b, ref innerRig, chest, moundW, outSign, -1f, out innerThumbMinDeg);
                }

                outerRig.fittedClearanceOffsetBreastLocal = b.InverseTransformVector(outerRig.hand.position - outerPosBefore);
                innerRig.fittedClearanceOffsetBreastLocal = b.InverseTransformVector(innerRig.hand.position - innerPosBefore);

                CacheFittedFingerPose(ref outerRig, outerFingerGap, outerThumbMinDeg);
                CacheFittedFingerPose(ref innerRig, innerFingerGap, innerThumbMinDeg);

                if (isPlusXL && _poseStepCount == 12)
                {
                    LogPlusXLPerFingerAudit(b, ref outerRig, outerRig.isLeft ? "L" : "R");
                    LogPlusXLPerFingerAudit(b, ref innerRig, innerRig.isLeft ? "L" : "R");
                }
            }
            else
            {
                // Apply cached breast-local clearance offsets & locked smooth finger/thumb pose -> 0.00 deg/frame jitter!
                outerRig.hand.position += b.TransformVector(outerRig.fittedClearanceOffsetBreastLocal);
                innerRig.hand.position += b.TransformVector(innerRig.fittedClearanceOffsetBreastLocal);
                ApplyCachedFingerPose(ref outerRig, out outerFingerGap, out outerThumbMinDeg);
                ApplyCachedFingerPose(ref innerRig, out innerFingerGap, out innerThumbMinDeg);
            }

            liveOuterPalmNrmW = outerRig.hand.TransformDirection(outerRig.palmNormalLocal).normalized;
            liveOuterPalmW = outerRig.hand.TransformPoint(outerRig.palmCenterLocal) + liveOuterPalmNrmW * (outerRig.palmHalfThickness * AppliedHandScale);
            liveInnerPalmNrmW = innerRig.hand.TransformDirection(innerRig.palmNormalLocal).normalized;
            liveInnerPalmW = innerRig.hand.TransformPoint(innerRig.palmCenterLocal) + liveInnerPalmNrmW * (innerRig.palmHalfThickness * AppliedHandScale);

            LastBreastMoundCenterWorld = moundW;
            LastBreastTipWorld = tipW;
            LastOuterPalmWorld = liveOuterPalmW;
            LastOuterPalmNormalWorld = liveOuterPalmNrmW;
            LastInnerPalmWorld = liveInnerPalmW;
            LastInnerPalmNormalWorld = liveInnerPalmNrmW;
            LastOuterPalmSkinGapMeters = EvaluateBreastSignedDistWorld(b, liveOuterPalmW, out _);
            LastInnerPalmSkinGapMeters = EvaluateBreastSignedDistWorld(b, liveInnerPalmW, out _);
            LastOuterWristUpDot = outerWristUpDot;
            LastInnerWristUpDot = innerWristUpDot;
            LastOuterFingerMeanGapMeters = outerFingerGap;
            LastInnerFingerMeanGapMeters = innerFingerGap;
            LastOuterThumbMinCurlDeg = outerThumbMinDeg;
            LastInnerThumbMinCurlDeg = innerThumbMinDeg;

            // Collect deeper back-side finger pad positions strictly behind the breast tip (>= 35mm clearance from tip!)
            _liveFingerTouchPts.Clear();
            float minTipClear = 999f;
            float tipPlaneZ = chest.InverseTransformPoint(tipW).z;
            void CollectHandPads(ref HandBoneRig rig, Vector3 palmInNrmW)
            {
                Transform[][] chains = { rig.indexChain, rig.middleChain, rig.ringChain, rig.littleChain };
                for (int ci = 0; ci < chains.Length; ci++)
                {
                    Transform padT = chains[ci][1] ?? chains[ci][0];
                    if (padT == null) continue;
                    Vector3 padW = padT.position + palmInNrmW * (rig.fingerHalfThickness * AppliedHandScale * 0.85f);
                    float tipDist = Vector3.Distance(padW, tipW);
                    if (tipDist < minTipClear) minTipClear = tipDist;
                    Vector3 padC = chest.InverseTransformPoint(padW);
                    if (tipDist >= 0.035f && padC.z <= tipPlaneZ - 0.025f && padC.x * outSign >= 0.008f)
                    {
                        _liveFingerTouchPts.Add(padW);
                    }
                }
            }
            CollectHandPads(ref outerRig, liveOuterPalmNrmW);
            CollectHandPads(ref innerRig, liveInnerPalmNrmW);
            minTipClear = Mathf.Min(minTipClear, Mathf.Min(Vector3.Distance(liveOuterPalmW, tipW), Vector3.Distance(liveInnerPalmW, tipW)));
            LastMinTipClearanceMeters = minTipClear;

            if (targetGpzBridge != null)
            {
                targetGpzBridge.SetExternalTwoHandLiveContacts(
                    moundW,
                    liveOuterPalmW, liveOuterPalmNrmW,
                    liveInnerPalmW, liveInnerPalmNrmW,
                    _liveFingerTouchPts);
            }
        }

        private void PoseSingleCuppingHand(
            ref HandBoneRig rig,
            Transform breastBone,
            Vector3 targetSkinWorld,
            Vector3 breastOutwardNormalWorld,
            Vector3 fingerDirHintWorld,
            Transform chest,
            Vector3 moundCenterWorld,
            float outSign,
            float handSideSign,
            bool solveFingerFit,
            out Vector3 innerPalmSkinWorld,
            out Vector3 innerPalmNormalWorld,
            out float wristUpDot,
            out float fingerMeanGapMeters,
            out float thumbMinCurlDeg)
        {
            Vector3 desiredPalmNrmW = -breastOutwardNormalWorld.normalized;
            Vector3 desiredFingerW = Vector3.ProjectOnPlane(fingerDirHintWorld, desiredPalmNrmW);
            if (desiredFingerW.sqrMagnitude < 1e-5f) desiredFingerW = Vector3.ProjectOnPlane(-chest.up - chest.forward, desiredPalmNrmW);
            desiredFingerW.Normalize();

            Vector3 curNrm = rig.palmNormalLocal.normalized;
            Vector3 curFng = Vector3.ProjectOnPlane(rig.fingerAxisLocal, curNrm).normalized;
            Quaternion qLocal = Quaternion.LookRotation(curFng, curNrm);
            Quaternion qTarget = Quaternion.LookRotation(desiredFingerW, desiredPalmNrmW);
            Quaternion handWorldRot = qTarget * Quaternion.Inverse(qLocal);

            rig.hand.localScale = rig.restLocalScale * AppliedHandScale;
            rig.hand.rotation = handWorldRot;

            // Place inner palm skin softly nested into the un-squished CPU breast skin so GPZ_Squish stops
            // EXACTLY 0.0mm flush on the palm with natural upward flesh bulge and ZERO floating air gap!
            // On PlusXL's flatter large mound (R~72mm), nest gently (-2.0mm) and auto-roll around the finger axis
            // so the entire knuckle ridge (Index..Little) lies 100% parallel to the live breast skin -> every finger hugs at ~0-2mm!
            bool isPlusXL = IsPlusXLVariant();
            bool useExactSkinFit = isPlusXL || useExactSkinFingerConformAllVariants;
            float effPalmClear = isPlusXL ? -0.0020f : palmClearanceMeters;
            float scaledThick = rig.palmHalfThickness * AppliedHandScale;
            Vector3 palmBoneOffsetW = rig.hand.TransformVector(rig.palmCenterLocal);
            Vector3 desiredPalmSkinW = targetSkinWorld + breastOutwardNormalWorld * effPalmClear;
            Vector3 desiredPalmBoneW = desiredPalmSkinW + breastOutwardNormalWorld * scaledThick;
            rig.hand.position = desiredPalmBoneW - palmBoneOffsetW;

            if (useExactSkinFit && rig.indexChain[0] != null && rig.littleChain[0] != null)
            {
                Vector3 baseFingerW = rig.hand.TransformDirection(rig.fingerAxisLocal).normalized;
                Vector3 pitchAxisW = Vector3.Cross(breastOutwardNormalWorld, baseFingerW);
                if (pitchAxisW.sqrMagnitude < 1e-5f) pitchAxisW = rig.hand.TransformDirection(rig.ulnarAxisLocal);
                pitchAxisW.Normalize();
                // Verify sign: +pitchDeg MUST swing the wrist (-baseFingerW) OUTWARD along +breastOutwardNormalWorld!
                if (Vector3.Dot(Quaternion.AngleAxis(10f, pitchAxisW) * (-baseFingerW), breastOutwardNormalWorld) < 0f)
                    pitchAxisW = -pitchAxisW;

                Vector3 pivotHandLocal = rig.palmCenterLocal;

                void ApplyRollAndPitch(ref HandBoneRig r, float rollDeg, float pitchDeg, float outPushMeters)
                {
                    Vector3 baseSkinW = desiredPalmSkinW + breastOutwardNormalWorld * outPushMeters;
                    r.hand.rotation = handWorldRot;
                    Vector3 rOff0 = r.hand.TransformVector(r.palmCenterLocal);
                    Vector3 rNrm0 = r.hand.TransformDirection(r.palmNormalLocal).normalized;
                    r.hand.position = (baseSkinW - rNrm0 * scaledThick) - rOff0;

                    Vector3 rRollAx = r.hand.TransformDirection(r.fingerAxisLocal).normalized;
                    Quaternion qRolled = Quaternion.AngleAxis(rollDeg, rRollAx) * handWorldRot;
                    r.hand.rotation = qRolled;
                    Vector3 rOff1 = r.hand.TransformVector(r.palmCenterLocal);
                    Vector3 rNrm1 = r.hand.TransformDirection(r.palmNormalLocal).normalized;
                    r.hand.position = (baseSkinW - rNrm1 * scaledThick) - rOff1;

                    if (Mathf.Abs(pitchDeg) > 1e-3f)
                    {
                        Vector3 pivotW = r.hand.TransformPoint(pivotHandLocal);
                        Vector3 pAx = Vector3.Cross(breastOutwardNormalWorld, r.hand.TransformDirection(r.fingerAxisLocal).normalized);
                        if (pAx.sqrMagnitude < 1e-5f) pAx = pitchAxisW;
                        pAx.Normalize();
                        Vector3 curFngW = r.hand.TransformDirection(r.fingerAxisLocal).normalized;
                        if (Vector3.Dot(Quaternion.AngleAxis(10f, pAx) * (-curFngW), breastOutwardNormalWorld) < 0f)
                            pAx = -pAx;
                        r.hand.rotation = Quaternion.AngleAxis(pitchDeg, pAx) * qRolled;
                        Vector3 newPivotW = r.hand.TransformPoint(pivotHandLocal);
                        r.hand.position += (pivotW - newPivotW);
                    }
                }

                if (solveFingerFit)
                {
                    ApplyLocalRots(rig.indexChain, rig.indexRestRot);
                    ApplyLocalRots(rig.middleChain, rig.middleRestRot);
                    ApplyLocalRots(rig.ringChain, rig.ringRestRot);
                    ApplyLocalRots(rig.littleChain, rig.littleRestRot);
                    float bestRoll = 0f;
                    float bestDiff = float.MaxValue;
                    for (int s = 0; s <= 48; s++)
                    {
                        float deg = Mathf.Lerp(-24f, 24f, s / 48f);
                        ApplyRollAndPitch(ref rig, deg, 0f, 0f);
                        Vector3 pIdx = rig.indexChain[1] != null ? rig.indexChain[1].position : rig.indexChain[0].position;
                        Vector3 pLit = rig.littleChain[1] != null ? rig.littleChain[1].position : rig.littleChain[0].position;
                        float sdIdx = EvaluateBreastSignedDistWorld(breastBone, pIdx, out _);
                        float sdLit = EvaluateBreastSignedDistWorld(breastBone, pLit, out _);
                        float diff = Mathf.Abs(sdIdx - sdLit);
                        if (diff < bestDiff) { bestDiff = diff; bestRoll = deg; }
                    }
                    rig.fittedPalmRollDeg = bestRoll;

                    // Jointly solve minimal (outward wrist pitch in 0..18 deg, small outward palm shift in 0..4mm)
                    // pivoted right at palmCenter so:
                    //   (1) EVERY true inner-wrist vertex clears the live PlusXL breast skin (>= +2.0mm -> ZERO inner-wrist clipping!),
                    //   (2) Palms stay flush (outPush <= 4.0mm -> ZERO floating palms!), AND
                    //   (3) Straight rest fingers stay outside deep burial so all 4 fingers drape cleanly at 0.0mm!
                    float bestPitch = 0f;
                    float bestPush = 0f;
                    float bestCost = float.MaxValue;
                    if (rig.wristSampleVertsLocal != null && rig.wristSampleVertsLocal.Count > 0)
                    {
                        Transform[][] fChains = { rig.indexChain, rig.middleChain, rig.ringChain, rig.littleChain };
                        for (int pi = 0; pi <= 8; pi++)
                        {
                            float outPush = pi * 0.0005f; // 0..4.0 mm max so palms NEVER float!
                            for (int si = 0; si <= 18; si++)
                            {
                                float pDeg = si * 1.0f; // 0..18 deg
                                ApplyRollAndPitch(ref rig, rig.fittedPalmRollDeg, pDeg, outPush);

                                float minWristSd = float.MaxValue;
                                for (int wi = 0; wi < rig.wristSampleVertsLocal.Count; wi++)
                                {
                                    float sd = EvaluateBreastSignedDistWorld(breastBone, rig.hand.TransformPoint(rig.wristSampleVertsLocal[wi]), out _);
                                    if (sd < minWristSd) minWristSd = sd;
                                }

                                float minFingerDistSd = float.MaxValue;
                                float minFingerInterSd = float.MaxValue;
                                if (rig.fingerSkinSamplesLocal != null)
                                {
                                    for (int fi = 0; fi < 4; fi++)
                                    {
                                        if (fChains[fi] != null && fChains[fi].Length >= 3 && fChains[fi][2] != null)
                                        {
                                            float sdI = EvaluateBoneSkinMinSd(breastBone, fChains[fi][1], rig.fingerSkinSamplesLocal[fi][1]);
                                            float sdF = EvaluateBoneSkinMinSd(breastBone, fChains[fi][2], rig.fingerSkinSamplesLocal[fi][2]);
                                            if (sdI < minFingerInterSd) minFingerInterSd = sdI;
                                            if (sdF < minFingerDistSd) minFingerDistSd = sdF;
                                        }
                                    }
                                }

                                float wristDeficit = Mathf.Max(0f, 0.0020f - minWristSd);
                                float fingerDeficit = Mathf.Max(0f, -0.0005f - minFingerDistSd) + Mathf.Max(0f, -0.0040f - minFingerInterSd);
                                float cost = wristDeficit * 45.0f + fingerDeficit * 28.0f + outPush * 1.6f + (pDeg / 18f) * 0.0035f;
                                if (cost < bestCost)
                                {
                                    bestCost = cost;
                                    bestPitch = pDeg;
                                    bestPush = outPush;
                                }
                            }
                        }

                        // Refine roll AFTER wrist pitch so Index & Little stay balanced and neither edge buries into the breast!
                        float refBestRoll = rig.fittedPalmRollDeg;
                        float refBestScore = float.MaxValue;
                        for (int s = 0; s <= 40; s++)
                        {
                            float rDeg = Mathf.Lerp(rig.fittedPalmRollDeg - 14f, rig.fittedPalmRollDeg + 14f, s / 40f);
                            ApplyRollAndPitch(ref rig, rDeg, bestPitch, bestPush);
                            float minW = float.MaxValue;
                            for (int wi = 0; wi < rig.wristSampleVertsLocal.Count; wi++)
                            {
                                float sd = EvaluateBreastSignedDistWorld(breastBone, rig.hand.TransformPoint(rig.wristSampleVertsLocal[wi]), out _);
                                if (sd < minW) minW = sd;
                            }
                            float sdIdxD = rig.fingerSkinSamplesLocal != null ? EvaluateBoneSkinMinSd(breastBone, rig.indexChain[2], rig.fingerSkinSamplesLocal[0][2]) : 0f;
                            float sdLitD = rig.fingerSkinSamplesLocal != null ? EvaluateBoneSkinMinSd(breastBone, rig.littleChain[2], rig.fingerSkinSamplesLocal[3][2]) : 0f;
                            float sdIdxI = rig.fingerSkinSamplesLocal != null ? EvaluateBoneSkinMinSd(breastBone, rig.indexChain[1], rig.fingerSkinSamplesLocal[0][1]) : 0f;
                            float wPen = Mathf.Max(0f, 0.0018f - minW) * 40.0f;
                            float idxPen = Mathf.Max(0f, -0.0005f - sdIdxD) * 20.0f + Mathf.Max(0f, -0.0040f - sdIdxI) * 14.0f;
                            float sc = Mathf.Abs(sdIdxD - sdLitD) + wPen + idxPen;
                            if (sc < refBestScore) { refBestScore = sc; refBestRoll = rDeg; }
                        }
                        rig.fittedPalmRollDeg = refBestRoll;
                    }
                    rig.fittedWristPitchDeg = bestPitch;
                    rig.fittedWristOutPushMeters = bestPush;
                }
                ApplyRollAndPitch(ref rig, rig.fittedPalmRollDeg, rig.fittedWristPitchDeg, rig.fittedWristOutPushMeters);
            }

            // Guard dorsal vertices during fit solve (offset is cached inside fittedClearanceOffsetBreastLocal so zero frame-to-frame pop!)
            float sdBeforeDorsal = EvaluateBreastSignedDistWorld(breastBone, desiredPalmSkinW, out _);
            float dorsalPushedMm = 0f;
            float effMaxOutward = isPlusXL ? 0.0060f : maxOutwardPalmNudgeMeters;
            if (solveFingerFit && rig.dorsalSampleVertsLocal != null && rig.dorsalSampleVertsLocal.Count > 0)
            {
                float worstDorsalPen = 0f;
                for (int i = 0; i < rig.dorsalSampleVertsLocal.Count; i++)
                {
                    Vector3 vw = rig.hand.TransformPoint(rig.dorsalSampleVertsLocal[i]);
                    float sd = EvaluateBreastSignedDistWorld(breastBone, vw, out _);
                    float deficit = 0.002f - sd;
                    if (deficit > worstDorsalPen) worstDorsalPen = deficit;
                }
                if (worstDorsalPen > 0.0004f)
                {
                    float push = Mathf.Min(worstDorsalPen, effMaxOutward);
                    rig.hand.position += breastOutwardNormalWorld * push;
                    dorsalPushedMm = push * 1000f;
                }
            }
            if (!_loggedDorsalDiag)
            {
                Debug.Log($"EXT_HAND_DORSAL[{(rig.isLeft ? "L" : "R")}]: InitPalmSd={sdBeforeDorsal * 1000f:F1}mm DorsalPushed={dorsalPushedMm:F1}mm ScaledThick={scaledThick * 1000f:F1}mm");
                if (handSideSign < 0f) _loggedDorsalDiag = true;
            }

            if (solveFingerFit)
            {
                fingerMeanGapMeters = ReconformFingersAndThumb(breastBone, ref rig, chest, moundCenterWorld, outSign, handSideSign, out thumbMinCurlDeg);
            }
            else
            {
                ApplyCachedFingerPose(ref rig, out fingerMeanGapMeters, out thumbMinCurlDeg);
            }
            innerPalmNormalWorld = rig.hand.TransformDirection(rig.palmNormalLocal).normalized;
            innerPalmSkinWorld = rig.hand.TransformPoint(rig.palmCenterLocal) + innerPalmNormalWorld * scaledThick;
            Vector3 wristCutDirW = -rig.hand.TransformDirection(rig.fingerAxisLocal).normalized;
            wristUpDot = Vector3.Dot(wristCutDirW, Vector3.up);
        }

        private static void CacheFittedFingerPose(ref HandBoneRig rig, float fingerGap, float thumbMinDeg)
        {
            rig.indexFittedRot  = CaptureLocalRots(rig.indexChain);
            rig.middleFittedRot = CaptureLocalRots(rig.middleChain);
            rig.ringFittedRot   = CaptureLocalRots(rig.ringChain);
            rig.littleFittedRot = CaptureLocalRots(rig.littleChain);
            rig.thumbFittedRot  = CaptureLocalRots(rig.thumbChain);
            rig.fittedFingerMeanGap = fingerGap;
            rig.fittedThumbMinDeg = thumbMinDeg;
            rig.hasFittedPose = true;
        }

        private static void ApplyCachedFingerPose(ref HandBoneRig rig, out float fingerGap, out float thumbMinDeg)
        {
            ApplyLocalRots(rig.indexChain,  rig.indexFittedRot);
            ApplyLocalRots(rig.middleChain, rig.middleFittedRot);
            ApplyLocalRots(rig.ringChain,   rig.ringFittedRot);
            ApplyLocalRots(rig.littleChain, rig.littleFittedRot);
            ApplyLocalRots(rig.thumbChain,  rig.thumbFittedRot);
            fingerGap = rig.fittedFingerMeanGap;
            thumbMinDeg = rig.fittedThumbMinDeg;
        }

        private static void ApplyLocalRots(Transform[] chain, Quaternion[] rots)
        {
            if (chain == null || rots == null) return;
            for (int i = 0; i < chain.Length && i < rots.Length; i++)
                if (chain[i] != null) chain[i].localRotation = rots[i];
        }

        private void LogPlusXLPerFingerAudit(Transform breastBone, ref HandBoneRig rig, string sideTag)
        {
            if (_handsSmr == null || _handsSmr.sharedMesh == null) return;
            if (_liveBakeTmpMesh == null) _liveBakeTmpMesh = new Mesh();
            _handsSmr.BakeMesh(_liveBakeTmpMesh, false);
            var hv = _liveBakeTmpMesh.vertices;
            var bws = _handsSmr.sharedMesh.boneWeights;
            var bones = _handsSmr.bones;
            Vector3 hPos = _handsSmr.transform.position;
            Quaternion hRot = _handsSmr.transform.rotation;

            if (rig.wristSampleVertsLocal != null && rig.wristSampleVertsLocal.Count > 0)
            {
                float minWristMm = 999f;
                for (int wi = 0; wi < rig.wristSampleVertsLocal.Count; wi++)
                {
                    float sdMm = EvaluateBreastSignedDistWorld(breastBone, rig.hand.TransformPoint(rig.wristSampleVertsLocal[wi]), out _) * 1000f;
                    if (sdMm < minWristMm) minWristMm = sdMm;
                }
                Debug.Log($"EXT_HAND_FINGER_AUDIT[PlusXL {sideTag} Wrist]: Pitch={rig.fittedWristPitchDeg:F1}deg Push={rig.fittedWristOutPushMeters * 1000f:F1}mm Roll={rig.fittedPalmRollDeg:F1}deg WristMin={minWristMm:F1}mm");
            }

            string[] names = { "Idx", "Mid", "Rng", "Lit", "Thm" };
            Transform[][] chains = { rig.indexChain, rig.middleChain, rig.ringChain, rig.littleChain, rig.thumbChain };
            Quaternion[][] rests = { rig.indexRestRot, rig.middleRestRot, rig.ringRestRot, rig.littleRestRot, rig.thumbRestRot };

            for (int ci = 0; ci < chains.Length; ci++)
            {
                var ch = chains[ci];
                if (ch == null || ch.Length < 3 || ch[0] == null || ch[1] == null || ch[2] == null) continue;
                float a0 = Quaternion.Angle(rests[ci][0], ch[0].localRotation);
                float a1 = Quaternion.Angle(rests[ci][1], ch[1].localRotation);
                float a2 = Quaternion.Angle(rests[ci][2], ch[2].localRotation);
                var bSet = new HashSet<int>();
                var iSet = new HashSet<int>();
                var dSet = new HashSet<int>();
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] == ch[0] || bones[bi] == ch[1] || bones[bi] == ch[2]) bSet.Add(bi);
                    if (bones[bi] == ch[1]) iSet.Add(bi);
                    if (bones[bi] == ch[2]) dSet.Add(bi);
                }
                float minAll = 999f, minInter = 999f, minDist = 999f, meanDist = 0f, minTip = 999f;
                int cntDist = 0;
                float maxTipSq = 0f;
                for (int vi = 0; vi < hv.Length && vi < bws.Length; vi++)
                {
                    var bw = bws[vi];
                    float wD = (dSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (dSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) + (dSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (dSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (wD >= 0.45f)
                    {
                        Vector3 wp = hPos + hRot * hv[vi];
                        float sq = (wp - ch[2].position).sqrMagnitude;
                        if (sq > maxTipSq) maxTipSq = sq;
                    }
                }
                for (int vi = 0; vi < hv.Length && vi < bws.Length; vi++)
                {
                    var bw = bws[vi];
                    float wAll = (bSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) + (bSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (wAll < 0.45f) continue;
                    Vector3 wp = hPos + hRot * hv[vi];
                    float sdMm = EvaluateBreastSignedDistWorld(breastBone, wp, out _) * 1000f;
                    if (sdMm < minAll) minAll = sdMm;
                    float wI = (iSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (iSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) + (iSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (iSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (wI >= 0.45f && sdMm < minInter) minInter = sdMm;
                    float wD = (dSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (dSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) + (dSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (dSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (wD >= 0.45f)
                    {
                        if (sdMm < minDist) minDist = sdMm;
                        if ((wp - ch[2].position).sqrMagnitude >= maxTipSq * 0.55f && sdMm < minTip) minTip = sdMm;
                        meanDist += sdMm;
                        cntDist++;
                    }
                }
                meanDist = cntDist > 0 ? meanDist / cntDist : 999f;
                Debug.Log($"EXT_HAND_FINGER_AUDIT[PlusXL {sideTag} {names[ci]}]: Deg=({a0:F0},{a1:F0},{a2:F0}) BakedMinAll={minAll:F1}mm InterMin={minInter:F1}mm DistMin={minDist:F1}mm TipMin={minTip:F1}mm DistMean={meanDist:F1}mm");
            }
        }

        private float ReconformFingersAndThumb(
            Transform breastBone,
            ref HandBoneRig rig,
            Transform chest,
            Vector3 moundCenterWorld,
            float outSign,
            float handSideSign,
            out float thumbMinCurlDeg)
        {
            Vector3 curlAxisHandLocal = Vector3.Cross(rig.fingerAxisLocal, rig.palmNormalLocal).normalized;
            float fingerRadW = rig.fingerHalfThickness * AppliedHandScale;

            if ((IsPlusXLVariant() || useExactSkinFingerConformAllVariants) && rig.fingerSkinSamplesLocal != null)
            {
                float g0 = ConformFingerExactSkinPlusXL(breastBone, ref rig, 0, rig.indexChain,  rig.indexRestRot,  curlAxisHandLocal, chest, moundCenterWorld, outSign, handSideSign);
                float g1 = ConformFingerExactSkinPlusXL(breastBone, ref rig, 1, rig.middleChain, rig.middleRestRot, curlAxisHandLocal, chest, moundCenterWorld, outSign, handSideSign);
                float g2 = ConformFingerExactSkinPlusXL(breastBone, ref rig, 2, rig.ringChain,   rig.ringRestRot,   curlAxisHandLocal, chest, moundCenterWorld, outSign, handSideSign);
                float g3 = ConformFingerExactSkinPlusXL(breastBone, ref rig, 3, rig.littleChain, rig.littleRestRot, curlAxisHandLocal, chest, moundCenterWorld, outSign, handSideSign);
                float gT = ConformThumbExactSkinPlusXL(breastBone, ref rig, chest, moundCenterWorld, outSign, handSideSign, out thumbMinCurlDeg);
                if (_poseStepCount == 12)
                {
                    Debug.Log($"EXT_HAND_FINGERS_DETAIL[{(IsPlusXLVariant() ? "PlusXL" : targetSoftBody.bodyShape.ToString())} {(rig.isLeft ? "L" : "R")}]: Gaps(mm) Idx={g0 * 1000f:F1} Mid={g1 * 1000f:F1} Rng={g2 * 1000f:F1} Lit={g3 * 1000f:F1} Thm={gT * 1000f:F1}");
                }
                return 0.20f * (g0 + g1 + g2 + g3 + gT);
            }

            float c0 = ConformFingerChainToBreast(breastBone, rig.hand, rig.indexChain,  rig.indexRestRot,  curlAxisHandLocal, fingerRadW, minFingerCurlDeg, maxFingerCurlDeg, chest, moundCenterWorld, outSign, handSideSign, out _);
            float c1 = ConformFingerChainToBreast(breastBone, rig.hand, rig.middleChain, rig.middleRestRot, curlAxisHandLocal, fingerRadW, minFingerCurlDeg, maxFingerCurlDeg, chest, moundCenterWorld, outSign, handSideSign, out _);
            float c2 = ConformFingerChainToBreast(breastBone, rig.hand, rig.ringChain,   rig.ringRestRot,   curlAxisHandLocal, fingerRadW, minFingerCurlDeg, maxFingerCurlDeg, chest, moundCenterWorld, outSign, handSideSign, out _);
            float c3 = ConformFingerChainToBreast(breastBone, rig.hand, rig.littleChain, rig.littleRestRot, curlAxisHandLocal, fingerRadW, minFingerCurlDeg, maxFingerCurlDeg, chest, moundCenterWorld, outSign, handSideSign, out _);
            // Natural Thumb CMC abduction + strictly positive inward IP curl (+8..+14 deg):
            //   SuperheroMale's rest thumb droops -2.7cm inward toward the palm; we open ONLY the CMC base (ThumbProximal)
            //   outward onto the upper-side breast skin while keeping Intermediate & Distal softly curved INWARD (+10 deg) ->
            //   ZERO backward hyperextension ("反りゼロ") AND flush contact along the breast!
            float cT = ConformThumbNaturallyToBreast(breastBone, ref rig, fingerRadW * 1.05f, chest, moundCenterWorld, outSign, handSideSign, out thumbMinCurlDeg);
            return 0.20f * (c0 + c1 + c2 + c3 + cT);
        }

        private float EvaluateBoneSkinMinSd(Transform breastBone, Transform bone, List<Vector3> samplesLocal)
        {
            if (bone == null || samplesLocal == null || samplesLocal.Count == 0) return 0.05f;
            float minSd = float.MaxValue;
            for (int k = 0; k < samplesLocal.Count; k++)
            {
                Vector3 wp = bone.TransformPoint(samplesLocal[k]);
                float sd = EvaluateBreastSignedDistWorld(breastBone, wp, out _);
                if (sd < minSd) minSd = sd;
            }
            return minSd < float.MaxValue ? minSd : 0.05f;
        }

        /// <summary>
        /// PlusXL-only exact 3-DOF (MCP, PIP, DIP) finger solver driven directly by real baked skin vertices of each phalanx:
        /// guarantees every fingertip (Idx/Mid/Rng) curls its DIP (第一関節) snugly onto the breast skin (0..-0.8mm)
        /// while preventing the Little finger (Lit) from ever sinking into the breast!
        /// </summary>
        private float ConformFingerExactSkinPlusXL(
            Transform breastBone,
            ref HandBoneRig rig,
            int fingerIdx,
            Transform[] chain,
            Quaternion[] restRots,
            Vector3 curlAxisHandLocal,
            Transform chest,
            Vector3 moundCenterWorld,
            float outSign,
            float handSideSign)
        {
            if (chain == null || chain.Length < 3 || chain[0] == null || chain[1] == null || chain[2] == null) return 0f;
            var samples = rig.fingerSkinSamplesLocal[fingerIdx];
            if (samples == null || samples[2] == null || samples[2].Count == 0) return 0f;

            Transform t0 = chain[0], t1 = chain[1], t2 = chain[2];
            t0.localRotation = restRots[0];
            t1.localRotation = restRots[1];
            t2.localRotation = restRots[2];

            Vector3 curlAxisW = rig.hand.TransformDirection(curlAxisHandLocal).normalized;
            Vector3 ax0 = t0.parent != null ? t0.parent.InverseTransformDirection(curlAxisW).normalized : curlAxisHandLocal;
            float moundXChest = chest.InverseTransformPoint(moundCenterWorld).x;
            bool isLittle = (fingerIdx == 3);

            // Little finger keeps strict positive clearance (+0.8mm on legacy PlusXL) so it NEVER sinks in;
            // When useExactSkinFingerConformAllVariants is active (Kneel02Partner), nest fingertips snugly onto
            // GPU-squished skin on ALL 3 variants (Cow100/Cow0: -2.5mm / Lit -1.2mm; PlusXL: -2.0mm / Lit -0.8mm)
            // and relax side guard from 14mm -> 4mm/6mm so inner Right-hand Mid/Rng/Lit curl fully flush!
            bool isPlusXL = IsPlusXLVariant();
            bool tighterCurve = !isPlusXL && useExactSkinFingerConformAllVariants;
            bool snugPlusXL = isPlusXL && useExactSkinFingerConformAllVariants;
            float effSideGuard = tighterCurve ? 0.004f : (snugPlusXL ? 0.006f : minFingerSideGuardMeters);
            float targetDistSd = isLittle
                ? (tighterCurve ? -0.0012f : (snugPlusXL ? -0.0008f : +0.0008f))
                : (tighterCurve ? -0.0025f : (snugPlusXL ? -0.0020f : -0.0002f));
            float targetInterMin = isLittle
                ? (tighterCurve ? -0.0015f : (snugPlusXL ? -0.0010f : +0.0006f))
                : (tighterCurve ? -0.0028f : (snugPlusXL ? -0.0022f : -0.0010f));
            float maxDeg0 = isLittle ? (tighterCurve ? 46f : (snugPlusXL ? 34f : 22f)) : (tighterCurve ? 62f : (snugPlusXL ? 48f : 34f));
            float maxDeg1 = isLittle ? (tighterCurve ? 64f : (snugPlusXL ? 50f : 34f)) : (tighterCurve ? 76f : (snugPlusXL ? 64f : 48f));
            float minDeg2 = isLittle ? 12f : 22f;
            float maxDeg2 = isLittle ? (tighterCurve ? 78f : (snugPlusXL ? 66f : 52f)) : (tighterCurve ? 88f : (snugPlusXL ? 80f : 72f));

            float ScorePose(float d0, float d1, float d2, out float sdDistOut)
            {
                t0.localRotation = Quaternion.AngleAxis(d0, ax0) * restRots[0];
                Vector3 ax1 = t1.parent != null ? t1.parent.InverseTransformDirection(curlAxisW).normalized : curlAxisHandLocal;
                t1.localRotation = Quaternion.AngleAxis(d1, ax1) * restRots[1];
                Vector3 ax2 = t2.parent != null ? t2.parent.InverseTransformDirection(curlAxisW).normalized : curlAxisHandLocal;
                t2.localRotation = Quaternion.AngleAxis(d2, ax2) * restRots[2];

                float sd1 = EvaluateBoneSkinMinSd(breastBone, t1, samples[1]);
                float sd2 = EvaluateBoneSkinMinSd(breastBone, t2, samples[2]);
                sdDistOut = sd2;

                float tipXRel = (chest.InverseTransformPoint(t2.position).x - moundXChest) * outSign * handSideSign;
                float sidePen = Mathf.Max(0f, effSideGuard - tipXRel);

                float distErr = sd2 < targetDistSd
                    ? (targetDistSd - sd2) * (isLittle ? 18.0f : 12.0f)
                    : (sd2 - targetDistSd) * 3.0f;
                float interPen = sd1 < targetInterMin
                    ? (targetInterMin - sd1) * (isLittle ? 16.0f : 9.0f)
                    : Mathf.Max(0f, sd1 - 0.0025f) * 1.2f;
                // Gentle anatomical shape preference: favor natural curved first joint (DIP) over flat straight tips
                float shapeBias = Mathf.Abs(d2 - Mathf.Clamp(d1 * 1.35f + 12f, minDeg2, maxDeg2)) * 0.000018f
                                + (d0 / 90f) * 0.00012f;
                return distErr + interPen + sidePen * 8.0f + shapeBias;
            }

            float best0 = 4f, best1 = 8f, best2 = minDeg2;
            float bestScore = float.MaxValue;
            // Stage 1: Coarse 3D search (7 x 7 x 8 = 392 evaluations)
            for (int i0 = 0; i0 <= 6; i0++)
            {
                float d0 = Mathf.Lerp(2f, maxDeg0, i0 / 6f);
                for (int i1 = 0; i1 <= 6; i1++)
                {
                    float d1 = Mathf.Lerp(3f, maxDeg1, i1 / 6f);
                    for (int i2 = 0; i2 <= 7; i2++)
                    {
                        float d2 = Mathf.Lerp(minDeg2, maxDeg2, i2 / 7f);
                        float sc = ScorePose(d0, d1, d2, out _);
                        if (sc < bestScore) { bestScore = sc; best0 = d0; best1 = d1; best2 = d2; }
                    }
                }
            }
            // Stage 2: Fine 3D refinement around best (+/- 5 deg, 1 deg resolution)
            float c0 = best0, c1 = best1, c2 = best2;
            for (int i0 = -3; i0 <= 3; i0++)
            {
                float d0 = Mathf.Clamp(c0 + i0 * 1.5f, 2f, maxDeg0);
                for (int i1 = -3; i1 <= 3; i1++)
                {
                    float d1 = Mathf.Clamp(c1 + i1 * 1.5f, 3f, maxDeg1);
                    for (int i2 = -3; i2 <= 3; i2++)
                    {
                        float d2 = Mathf.Clamp(c2 + i2 * 2.0f, minDeg2, maxDeg2);
                        float sc = ScorePose(d0, d1, d2, out _);
                        if (sc < bestScore) { bestScore = sc; best0 = d0; best1 = d1; best2 = d2; }
                    }
                }
            }

            ScorePose(best0, best1, best2, out float finalSd2);
            return finalSd2;
        }

        /// <summary>
        /// PlusXL-only exact 3-DOF (CMC, IP1, IP2) thumb solver driven directly by real baked thumb skin vertices:
        /// keeps IP1/IP2 strictly positive (zero backward hyperextension) while curving BOTH thumb segments
        /// smoothly along the breast skin so the thumb never floats away!
        /// </summary>
        private float ConformThumbExactSkinPlusXL(
            Transform breastBone,
            ref HandBoneRig rig,
            Transform chest,
            Vector3 moundCenterWorld,
            float outSign,
            float handSideSign,
            out float ipCurlDegOut)
        {
            ipCurlDegOut = 10f;
            if (rig.thumbChain == null || rig.thumbChain.Length < 3 || rig.thumbChain[0] == null || rig.thumbChain[1] == null || rig.thumbChain[2] == null) return 0f;
            var samples = rig.fingerSkinSamplesLocal[4];
            if (samples == null || samples[2] == null || samples[2].Count == 0) return 0f;

            Transform t0 = rig.thumbChain[0], t1 = rig.thumbChain[1], t2 = rig.thumbChain[2];
            Quaternion[] thumbRests = rig.thumbRestRot;
            Vector3 thumbCurlLocal = rig.thumbCurlAxisLocal;
            t0.localRotation = thumbRests[0];
            t1.localRotation = thumbRests[1];
            t2.localRotation = thumbRests[2];

            Vector3 curlAxisW = rig.hand.TransformDirection(thumbCurlLocal).normalized;
            Vector3 ax0 = t0.parent != null ? t0.parent.InverseTransformDirection(curlAxisW).normalized : thumbCurlLocal;
            float moundXChest = chest.InverseTransformPoint(moundCenterWorld).x;

            // Inner (cleavage-side) hand uses handSideSign < 0: right hand when grabbing Breast_R, left hand when grabbing Breast_L.
            bool isInnerThumb = handSideSign < 0f;
            float d0Min = isInnerThumb ? -74f : -86f;
            float d1Max = isInnerThumb ? 32f : 44f;
            float d2Min = isInnerThumb ? 22f : 14f;
            float d2Max = isInnerThumb ? 54f : 62f;

            // Identify the actual distal-tip vertices (furthest 30% from t2 origin in t2-local space) so we drive the TRUE fingertip!
            List<Vector3> tipOnlySamples = null;
            if (samples[2].Count >= 4)
            {
                float maxSq = 0f;
                for (int k = 0; k < samples[2].Count; k++)
                {
                    float sq = samples[2][k].sqrMagnitude;
                    if (sq > maxSq) maxSq = sq;
                }
                float threshSq = maxSq * 0.55f;
                tipOnlySamples = new List<Vector3>(12);
                for (int k = 0; k < samples[2].Count; k++)
                    if (samples[2][k].sqrMagnitude >= threshSq) tipOnlySamples.Add(samples[2][k]);
            }

            float ScoreThumb(float d0, float d1, float d2, out float sdDistOut)
            {
                t0.localRotation = Quaternion.AngleAxis(d0, ax0) * thumbRests[0];
                Vector3 ax1 = t1.parent != null ? t1.parent.InverseTransformDirection(curlAxisW).normalized : thumbCurlLocal;
                t1.localRotation = Quaternion.AngleAxis(d1, ax1) * thumbRests[1];
                Vector3 ax2 = t2.parent != null ? t2.parent.InverseTransformDirection(curlAxisW).normalized : thumbCurlLocal;
                t2.localRotation = Quaternion.AngleAxis(d2, ax2) * thumbRests[2];

                float sd1 = EvaluateBoneSkinMinSd(breastBone, t1, samples[1]);
                float sd2 = EvaluateBoneSkinMinSd(breastBone, t2, samples[2]);
                float sdTip = (tipOnlySamples != null && tipOnlySamples.Count > 0)
                    ? EvaluateBoneSkinMinSd(breastBone, t2, tipOnlySamples)
                    : sd2;
                sdDistOut = sdTip;

                float tipXRel = (chest.InverseTransformPoint(t2.position).x - moundXChest) * outSign * handSideSign;
                float sidePen = Mathf.Max(0f, minFingerSideGuardMeters - tipXRel);

                if (isInnerThumb)
                {
                    // Drive TRUE inner-thumb fingertip (sdTip) flush onto -1.2mm (accounts for GPZ_Squish under the thumb)
                    // AND keep ThumbIntermediate (sd1) snug along the breast skin so the entire thumb hugs cleanly!
                    float tipErr = sdTip < -0.0014f ? (-0.0014f - sdTip) * 14.0f : (sdTip + 0.0014f) * 8.0f;
                    float distPen = sd2 < -0.0026f ? (-0.0026f - sd2) * 12.0f : 0f;
                    float interErr = sd1 < -0.0020f ? (-0.0020f - sd1) * 10.0f : (sd1 + 0.0005f) * 4.5f;
                    float shapeBias = Mathf.Abs(d2 - 36f) * 0.000018f + Mathf.Abs(d1 - 18f) * 0.000018f;
                    return tipErr + distPen + interErr + sidePen * 8.0f + shapeBias;
                }

                float distErrL = sdTip < -0.0010f ? (-0.0010f - sdTip) * 12.0f : (sdTip + 0.0010f) * 5.0f;
                float interErrL = sd1 < -0.0015f ? (-0.0015f - sd1) * 10.0f : Mathf.Max(0f, sd1 - 0.0015f) * 2.5f;
                float shapeBiasL = Mathf.Abs(d2 - (d1 + 10f)) * 0.000015f;
                return distErrL + interErrL + sidePen * 8.0f + shapeBiasL;
            }

            float best0 = -20f, best1 = 14f, best2 = isInnerThumb ? 40f : 22f;
            float bestScore = float.MaxValue;
            for (int i0 = 0; i0 <= 12; i0++)
            {
                float d0 = Mathf.Lerp(d0Min, 30f, i0 / 12f);
                for (int i1 = 0; i1 <= 6; i1++)
                {
                    float d1 = Mathf.Lerp(8f, d1Max, i1 / 6f);
                    for (int i2 = 0; i2 <= 7; i2++)
                    {
                        float d2 = Mathf.Lerp(d2Min, d2Max, i2 / 7f);
                        float sc = ScoreThumb(d0, d1, d2, out _);
                        if (sc < bestScore) { bestScore = sc; best0 = d0; best1 = d1; best2 = d2; }
                    }
                }
            }
            float c0 = best0, c1 = best1, c2 = best2;
            for (int i0 = -3; i0 <= 3; i0++)
            {
                float d0 = Mathf.Clamp(c0 + i0 * 1.5f, d0Min, 30f);
                for (int i1 = -3; i1 <= 3; i1++)
                {
                    float d1 = Mathf.Clamp(c1 + i1 * 1.5f, 8f, d1Max);
                    for (int i2 = -3; i2 <= 3; i2++)
                    {
                        float d2 = Mathf.Clamp(c2 + i2 * 1.5f, d2Min, d2Max);
                        float sc = ScoreThumb(d0, d1, d2, out _);
                        if (sc < bestScore) { bestScore = sc; best0 = d0; best1 = d1; best2 = d2; }
                    }
                }
            }

            ScoreThumb(best0, best1, best2, out float finalSd2);
            ipCurlDegOut = best1;
            return finalSd2;
        }

        private float ConformThumbNaturallyToBreast(
            Transform breastBone,
            ref HandBoneRig rig,
            float thumbRadWorld,
            Transform chest,
            Vector3 moundCenterWorld,
            float outSign,
            float handSideSign,
            out float ipCurlDegOut)
        {
            ipCurlDegOut = 10f;
            if (rig.thumbChain == null || rig.thumbChain.Length < 3 || rig.thumbChain[0] == null) return 0f;
            Transform t0 = rig.thumbChain[0]; // CMC / Proximal base
            Transform t1 = rig.thumbChain[1]; // MCP / Intermediate
            Transform t2 = rig.thumbChain[2]; // IP / Distal

            t0.localRotation = rig.thumbRestRot[0];
            t1.localRotation = rig.thumbRestRot[1];
            t2.localRotation = rig.thumbRestRot[2];

            bool isPlusXL = IsPlusXLVariant();
            Vector3 curlAxisW = rig.hand.TransformDirection(rig.thumbCurlAxisLocal).normalized;
            float ip1Deg = isPlusXL ? 10f : 12f;
            float ip2Deg = isPlusXL ? 18f : thumbDistalJointCurlDeg;
            ipCurlDegOut = ip1Deg;

            Vector3 ax0Local = t0.parent != null ? t0.parent.InverseTransformDirection(curlAxisW).normalized : rig.thumbCurlAxisLocal;
            Vector3 distTipLocal = t2.localPosition.sqrMagnitude > 1e-6f ? t2.localPosition * 0.65f : Vector3.zero;
            float effFingerClear = isPlusXL ? -0.0005f : fingerClearanceMeters;
            float desiredDist = thumbRadWorld + effFingerClear;
            float moundXChest = chest.InverseTransformPoint(moundCenterWorld).x;

            float bestCmcDeg = -24f;
            float bestScore = float.MaxValue;
            float cmcMin = isPlusXL ? -74f : -56f;
            float cmcMax = isPlusXL ? 36f : 6f;
            const int steps = 48;
            for (int s = 0; s <= steps; s++)
            {
                float cmcDeg = Mathf.Lerp(cmcMin, cmcMax, (float)s / steps);
                t0.localRotation = Quaternion.AngleAxis(cmcDeg, ax0Local) * rig.thumbRestRot[0];
                Vector3 ax1Local = t1.parent != null ? t1.parent.InverseTransformDirection(curlAxisW).normalized : rig.thumbCurlAxisLocal;
                t1.localRotation = Quaternion.AngleAxis(ip1Deg, ax1Local) * rig.thumbRestRot[1];
                Vector3 ax2Local = t2.parent != null ? t2.parent.InverseTransformDirection(curlAxisW).normalized : rig.thumbCurlAxisLocal;
                t2.localRotation = Quaternion.AngleAxis(ip2Deg, ax2Local) * rig.thumbRestRot[2];

                Vector3 p1W = t1.position;
                Vector3 p2W = t2.position;
                Vector3 tipW = t2.TransformPoint(distTipLocal);
                float sd1 = EvaluateBreastSignedDistWorld(breastBone, p1W, out _);
                float sd2 = EvaluateBreastSignedDistWorld(breastBone, p2W, out _);
                float sdTip = EvaluateBreastSignedDistWorld(breastBone, tipW, out _);
                float sdMin = isPlusXL ? Mathf.Min(sd2, sdTip) : Mathf.Min(sd1, Mathf.Min(sd2, sdTip));

                // Keep thumb tip on its own side of Breast_R center so left & right thumbs never collide!
                float tipXRel = (chest.InverseTransformPoint(tipW).x - moundXChest) * outSign * handSideSign;
                float sidePen = Mathf.Max(0f, minFingerSideGuardMeters - tipXRel);

                float err = (sdMin < desiredDist ? (desiredDist - sdMin) * (isPlusXL ? 6.0f : 4.0f) : (sdMin - desiredDist)) + sidePen * 6.0f;
                if (err < bestScore)
                {
                    bestScore = err;
                    bestCmcDeg = cmcDeg;
                }
            }

            t0.localRotation = Quaternion.AngleAxis(bestCmcDeg, ax0Local) * rig.thumbRestRot[0];
            Vector3 fAx1 = t1.parent != null ? t1.parent.InverseTransformDirection(curlAxisW).normalized : rig.thumbCurlAxisLocal;
            t1.localRotation = Quaternion.AngleAxis(ip1Deg, fAx1) * rig.thumbRestRot[1];
            Vector3 fAx2 = t2.parent != null ? t2.parent.InverseTransformDirection(curlAxisW).normalized : rig.thumbCurlAxisLocal;
            t2.localRotation = Quaternion.AngleAxis(ip2Deg, fAx2) * rig.thumbRestRot[2];

            Vector3 finalTipW = t2.TransformPoint(distTipLocal);
            return EvaluateBreastSignedDistWorld(breastBone, finalTipW, out _) - thumbRadWorld;
        }

        private void ResolveHandClearances(
            Transform targetBreast,
            Transform oppBreast,
            Vector3 outerPushDirW,
            Vector3 innerPushDirW,
            ref HandBoneRig outerRig,
            ref HandBoneRig innerRig,
            Transform chest,
            float outSign)
        {
            if (_handsSmr == null || _isLeftHandVert == null || _isRightHandVert == null) return;
            if (_liveBakeTmpMesh == null) _liveBakeTmpMesh = new Mesh();

            bool[] outerMask = outerRig.isLeft ? _isLeftHandVert : _isRightHandVert;
            bool[] innerMask = innerRig.isLeft ? _isLeftHandVert : _isRightHandVert;
            bool isPlusXL = IsPlusXLVariant();
            float maxPushBudget = isPlusXL ? 0.0065f : maxOutwardPalmNudgeMeters;
            int maxIters = isPlusXL ? 4 : 3;
            float outerTotalPushed = 0f;
            float innerTotalPushed = 0f;
            float innerOppSlid = 0f;
            float maxOppSlideBudget = useExactSkinFingerConformAllVariants ? (isPlusXL ? 0.012f : 0.004f) : 0.066f;

            for (int iter = 0; iter < maxIters; iter++)
            {
                _handsSmr.BakeMesh(_liveBakeTmpMesh, false);
                var hv = _liveBakeTmpMesh.vertices;
                Vector3 hPos = _handsSmr.transform.position;
                Quaternion hRot = _handsSmr.transform.rotation;

                float worstOuterDorsal = 0f;
                float worstInnerDorsal = 0f;
                float worstInnerOppPen = 0f;

                int vStep = isPlusXL ? 2 : 3;
                for (int vi = 0; vi < hv.Length; vi += vStep)
                {
                    bool isOut = vi < outerMask.Length && outerMask[vi];
                    bool isIn = vi < innerMask.Length && innerMask[vi];
                    if (!isOut && !isIn) continue;

                    Vector3 wp = hPos + hRot * hv[vi];
                    bool isDorsal = _isDorsalHandVert != null && vi < _isDorsalHandVert.Length && _isDorsalHandVert[vi];
                    if (isDorsal)
                    {
                        float sdTgt = EvaluateBreastSignedDistWorld(targetBreast, wp, out _);
                        float pen = (isPlusXL ? 0.0020f : 0.0015f) - sdTgt;
                        if (isOut && pen > worstOuterDorsal) worstOuterDorsal = pen;
                        if (isIn && pen > worstInnerDorsal) worstInnerDorsal = pen;
                    }

                    if (isIn && oppBreast != null && _oppSurfPosLocal.Count > 0)
                    {
                        float sdOpp = EvaluateOppBreastSignedDistWorld(oppBreast, wp);
                        float penOpp = 0.0015f - sdOpp;
                        if (penOpp > worstInnerOppPen) worstInnerOppPen = penOpp;
                    }
                }

                bool moved = false;
                float outerRem = Mathf.Max(0f, maxPushBudget - outerTotalPushed);
                if (worstOuterDorsal > 0.0005f && outerRem > 0.0002f)
                {
                    float step = Mathf.Min(worstOuterDorsal, outerRem);
                    outerRig.hand.position += outerPushDirW * step;
                    outerTotalPushed += step;
                    moved = true;
                }
                float innerRem = Mathf.Max(0f, maxPushBudget - innerTotalPushed);
                if (worstInnerDorsal > 0.0005f && innerRem > 0.0002f && worstInnerOppPen <= 0.0005f)
                {
                    float step = Mathf.Min(worstInnerDorsal, innerRem);
                    innerRig.hand.position += innerPushDirW * step;
                    innerTotalPushed += step;
                    moved = true;
                }
                if (worstInnerOppPen > 0.0005f && innerOppSlid < maxOppSlideBudget - 0.0002f)
                {
                    // Slide inner hand gently FORWARD & DOWN along Breast_R's inner belly where Breast_L yaw opens wide!
                    float slideStep = Mathf.Min(worstInnerOppPen, Mathf.Min(0.022f, maxOppSlideBudget - innerOppSlid));
                    Vector3 slideDir = (chest.right * (outSign * 0.30f) - chest.up * 0.55f + chest.forward * 0.78f).normalized;
                    innerRig.hand.position += slideDir * slideStep;
                    innerOppSlid += slideStep;

                    // Project inner palm straight back onto targetBreast's curved skin surface when exact-skin mode is active
                    // so clearing the opposite breast slides ALONG the curved breast instead of lifting the palm & fingers into mid-air!
                    if (useExactSkinFingerConformAllVariants)
                    {
                        Vector3 inPalmNrmW = innerRig.hand.TransformDirection(innerRig.palmNormalLocal).normalized;
                        Vector3 inPalmSkinW = innerRig.hand.TransformPoint(innerRig.palmCenterLocal) + inPalmNrmW * (innerRig.palmHalfThickness * AppliedHandScale);
                        float sdBreast = EvaluateBreastSignedDistWorld(targetBreast, inPalmSkinW, out Vector3 breastOutNrmW);
                        float targetPalmSd = isPlusXL ? -0.0020f : -0.0025f;
                        if (sdBreast > targetPalmSd + 0.0004f)
                        {
                            // -breastOutNrmW on the inner side points AWAY from oppBreast (+outSign * chest.right) right onto targetBreast!
                            float pullM = Mathf.Min(sdBreast - targetPalmSd, 0.020f);
                            innerRig.hand.position -= breastOutNrmW * pullM;
                        }
                    }
                    moved = true;
                }
                if (!moved) break;
            }
        }

        private float ConformFingerChainToBreast(
            Transform breastBone,
            Transform hand,
            Transform[] chain,
            Quaternion[] restRots,
            Vector3 curlAxisHandLocal,
            float fingerRadWorld,
            float minCurlDeg,
            float maxCurlDeg,
            Transform chest,
            Vector3 moundCenterWorld,
            float outSign,
            float handSideSign,
            out float minAppliedDeg)
        {
            minAppliedDeg = minCurlDeg;
            if (chain == null || restRots == null || hand == null) return 0f;
            bool isPlusXL = IsPlusXLVariant();
            Vector3 curlAxisW = hand.TransformDirection(curlAxisHandLocal).normalized;
            float effFingerClear = isPlusXL ? -0.0008f : fingerClearanceMeters;
            float desiredDist = fingerRadWorld + effFingerClear;
            float moundXChest = chest.InverseTransformPoint(moundCenterWorld).x;

            for (int i = 0; i < chain.Length && i < restRots.Length; i++)
            {
                if (chain[i] != null) chain[i].localRotation = restRots[i];
            }

            // Strictly non-negative lower bound (NEVER hyperextend fingers backward!)
            float safeMin = Mathf.Max(2f, minCurlDeg);
            float safeMax = Mathf.Max(safeMin + 4f, isPlusXL ? 46f : maxCurlDeg);
            minAppliedDeg = safeMax;
            float gapSum = 0f;
            int gapCnt = 0;

            for (int i = 0; i < 3 && i < chain.Length; i++)
            {
                Transform t = chain[i];
                if (t == null) continue;
                Transform child = (i + 1 < chain.Length) ? chain[i + 1] : null;
                Vector3 axisLocal = t.parent != null
                    ? t.parent.InverseTransformDirection(curlAxisW).normalized
                    : curlAxisHandLocal;

                // Per-joint anatomical curl envelope:
                //   i=0 (Proximal/MCP): gentle base wrap (wider range on PlusXL so tangent palms wrap snugly onto the breast!)
                //   i=1 (Intermediate/PIP): smooth mid-contour wrap
                //   i=2 (Distal/DIP = 第一関節): deeper bend so each fingertip hugs the curved breast surface cleanly!
                float xlDistalMin = isPlusXL ? 6f : minDistalJointCurlDeg;
                float xlDistalMax = isPlusXL ? 68f : maxDistalJointCurlDeg;
                float xlPipMin = isPlusXL ? 2f : 6f;
                float xlPipMax = isPlusXL ? 54f : Mathf.Max(safeMax, 30f);
                float jointMin = i == 2 ? Mathf.Max(safeMin, xlDistalMin) : (i == 1 ? Mathf.Max(safeMin, xlPipMin) : safeMin);
                float jointMax = i == 2 ? Mathf.Max(jointMin + 6f, xlDistalMax) : (i == 1 ? xlPipMax : safeMax);

                Vector3 segEndLocal;
                if (child != null && child.localPosition.sqrMagnitude > 1e-6f)
                {
                    segEndLocal = child.localPosition;
                }
                else
                {
                    segEndLocal = t.localPosition.sqrMagnitude > 1e-6f
                        ? t.localPosition * 0.65f
                        : t.InverseTransformVector(hand.TransformDirection(curlAxisHandLocal)) * 0.015f;
                }

                float bestDeg = jointMin;
                float bestScore = float.MaxValue;
                const int steps = 56;
                for (int s = 0; s <= steps; s++)
                {
                    float deg = Mathf.Lerp(jointMin, jointMax, (float)s / steps);
                    t.localRotation = Quaternion.AngleAxis(deg, axisLocal) * restRots[i];
                    Vector3 endW = t.TransformPoint(segEndLocal);
                    Vector3 midW = Vector3.Lerp(t.position, endW, 0.5f);
                    float sdEnd = EvaluateBreastSignedDistWorld(breastBone, endW, out _);
                    float sdMid = EvaluateBreastSignedDistWorld(breastBone, midW, out _);
                    // On PlusXL, drive each phalanx by its distal endpoint (sdEnd) so a snug palm-side knuckle base
                    // does NOT block MCP/PIP from curling the finger right onto the breast skin, while still guarding deep mid-burial!
                    float sdEval = isPlusXL ? sdEnd : Mathf.Min(sdEnd, sdMid);

                    // Enforce side-guard around Breast_R center so Left & Right hands' fingertips NEVER collide!
                    float endXRel = (chest.InverseTransformPoint(endW).x - moundXChest) * outSign * handSideSign;
                    float sidePen = Mathf.Max(0f, minFingerSideGuardMeters - endXRel);

                    // On Distal (第一関節), target flush inner-pad contact (-0.0015m on Cow0/Cow100, -0.0010m snug kiss on PlusXL)
                    float jointDesired = i == 2 ? (fingerRadWorld + (isPlusXL ? -0.0010f : -0.0015f)) : desiredDist;
                    float midDeepPen = isPlusXL ? Mathf.Max(0f, (fingerRadWorld - 0.0032f) - sdMid) * 8.0f : 0f;
                    float err = (sdEval < jointDesired ? (jointDesired - sdEval) * (isPlusXL ? 7.0f : 4.0f) : (sdEval - jointDesired)) + midDeepPen + sidePen * 8.0f;
                    if (err < bestScore)
                    {
                        bestScore = err;
                        bestDeg = deg;
                    }
                }

                t.localRotation = Quaternion.AngleAxis(bestDeg, axisLocal) * restRots[i];
                if (bestDeg < minAppliedDeg) minAppliedDeg = bestDeg;
                Vector3 finalEndW = t.TransformPoint(segEndLocal);
                gapSum += EvaluateBreastSignedDistWorld(breastBone, finalEndW, out _) - fingerRadWorld;
                gapCnt++;
            }
            return gapCnt > 0 ? (gapSum / gapCnt) : 0f;
        }

        private static Transform[] GetFingerChain(Animator anim, HumanBodyBones b0, HumanBodyBones b1, HumanBodyBones b2)
        {
            return new[]
            {
                anim.GetBoneTransform(b0),
                anim.GetBoneTransform(b1),
                anim.GetBoneTransform(b2)
            };
        }

        private static Quaternion[] CaptureLocalRots(Transform[] chain)
        {
            var rots = new Quaternion[chain.Length];
            for (int i = 0; i < chain.Length; i++)
                rots[i] = chain[i] != null ? chain[i].localRotation : Quaternion.identity;
            return rots;
        }

        public struct SolvedHandPose
        {
            public bool Valid;
            public bool IsLeft;
            public Vector3 HandWorldPos;
            public Quaternion HandWorldRot;
            public float AppliedScale;
            public float NativeHandLengthMeters;
            public Vector3 PalmNormalLocal;
            public Vector3 FingerAxisLocal;
            public Vector3 UlnarAxisLocal;
            public (HumanBodyBones bone, Quaternion localRot)[] FingerLocalRots;
        }

        public float NativeAvgHandLengthMeters => 0.5f * (_rigL.handLengthMeters + _rigR.handLengthMeters);

        public bool TryGetSolvedHandPose(bool isLeft, out SolvedHandPose pose)
        {
            HandBoneRig r = isLeft ? _rigL : _rigR;
            pose = default;
            if (!r.valid || r.hand == null) return false;

            var list = new List<(HumanBodyBones, Quaternion)>(15);
            void AddChain(Transform[] chain, HumanBodyBones b0, HumanBodyBones b1, HumanBodyBones b2)
            {
                if (chain == null) return;
                if (chain.Length > 0 && chain[0] != null) list.Add((b0, chain[0].localRotation));
                if (chain.Length > 1 && chain[1] != null) list.Add((b1, chain[1].localRotation));
                if (chain.Length > 2 && chain[2] != null) list.Add((b2, chain[2].localRotation));
            }

            if (isLeft)
            {
                AddChain(r.indexChain, HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal);
                AddChain(r.middleChain, HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal);
                AddChain(r.ringChain, HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal);
                AddChain(r.littleChain, HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal);
                AddChain(r.thumbChain, HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal);
            }
            else
            {
                AddChain(r.indexChain, HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal);
                AddChain(r.middleChain, HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal);
                AddChain(r.ringChain, HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal);
                AddChain(r.littleChain, HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal);
                AddChain(r.thumbChain, HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal);
            }

            pose = new SolvedHandPose
            {
                Valid = true,
                IsLeft = isLeft,
                HandWorldPos = r.hand.position,
                HandWorldRot = r.hand.rotation,
                AppliedScale = AppliedHandScale,
                NativeHandLengthMeters = r.handLengthMeters,
                PalmNormalLocal = r.palmNormalLocal,
                FingerAxisLocal = r.fingerAxisLocal,
                UlnarAxisLocal = r.ulnarAxisLocal,
                FingerLocalRots = list.ToArray()
            };
            return true;
        }

        public void Cleanup()
        {
            if (targetGpzBridge != null)
            {
                targetGpzBridge.ClearExternalTwoHandLiveContacts();
            }
            if (_liveBakeTmpMesh != null)
            {
                DestroyImmediate(_liveBakeTmpMesh);
                _liveBakeTmpMesh = null;
            }
            if (_maskedHandsMesh != null)
            {
                DestroyImmediate(_maskedHandsMesh);
                _maskedHandsMesh = null;
            }
            if (externalCharacterInstance != null)
            {
                DestroyImmediate(externalCharacterInstance);
                externalCharacterInstance = null;
            }
        }

        private void OnDestroy()
        {
            Cleanup();
        }
    }
}
