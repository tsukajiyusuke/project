using System;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Reusable runtime/editor kinematic solver that poses a supine Humanoid partner
    /// with:
    ///   - Upper back (UpperChest/Chest, neck, shoulders, arms) rigidly anchored to the floor (0.00mm drift)
    ///   - Both feet soles planted flat and rigidly anchored on the floor (0.00mm drift)
    ///   - Knees bent and legs spread open so the partner's thighs rest cleanly on Milltina's forearms
    ///   - Pelvis (Hips), lumbar/thoracic spine arch, and 2-bone knee flexion continuously following
    ///     Milltina's upward/downward forearm motion on every frame.
    /// </summary>
    public sealed class SupinePartnerForearmBridgeSolver : IDisposable
    {
        public struct Config
        {
            public float ForearmContactT;       // 0=elbow, 1=hand (default 0.58)
            public float ForearmRadiusMeters;   // Milltina forearm radius (~0.028m)
            public float ThighRadiusMeters;     // Partner thigh underside radius (<=0: auto-measured)
            public float ContactClearanceMeters;// Target vertical gap between thigh skin and forearm skin (default 0.001m)
            public float FootSpreadHalfX;       // World |X| of planted feet (<=0: auto from Milltina knees + forearm width)
            public float FootZOffsetFromElbow;  // Z offset of planted feet relative to Milltina elbow Z
            public float HipsZOffsetFromArmMid; // Z offset of rest pelvis relative to Milltina forearm contact Z
            public float KneeOutwardDeg;        // Outward knee pole tilt at lowest forearm phase (degrees, opens thighs)
            public float KneeOutwardHighDeg;    // Outward knee pole tilt at highest forearm phase (degrees, lifts knees)
            public float ToeOutwardDeg;         // Outward yaw of planted feet in floor plane (degrees)
            public float ArmDownDeg;            // Relaxed arms alongside torso on floor (degrees)
            public float MinArchDeg;            // Lower bound for spine bridge angle (at lift01=0)
            public float MaxArchDeg;            // Upper bound for spine bridge angle (at lift01=1)
            public bool UseTargetPlugAnchor;    // Align crotch-apex+3cm to TargetPlugBaseWorld & lowest butt to TargetLowestButtY
            public Vector3 TargetPlugBaseWorld; // Reference plug base world position (e.g. Seiza Hasami Normal plug base)
            public Vector3 TargetPlugAxisWorld; // Reference plug insertion axis (base -> tip, normalized)
            public float PlugBaseEmbedMeters;   // Embed plug base into crotch+3cm skin along -TargetPlugAxisWorld so root never floats (default 0.014m)
            public float TargetLowestButtY;     // Fallback scalar butt minY if MilltinaThighSurfaceVerts is null/empty
            public Vector3[] MilltinaThighSurfaceVerts; // Optional baked world vertices of Milltina's seated thighs for exact butt-on-thigh contact
            public float ButtOnThighClearanceMeters;    // Target vertical clearance above Milltina thigh top at lowest phase (default 0.002m)

            public static Config Default => new Config
            {
                ForearmContactT = 0.65f,
                ForearmRadiusMeters = 0.022f,
                ThighRadiusMeters = -1f,
                ContactClearanceMeters = 0.006f,
                FootSpreadHalfX = 0.170f,
                FootZOffsetFromElbow = -0.025f,
                HipsZOffsetFromArmMid = 0.210f,
                KneeOutwardDeg = 20f,
                KneeOutwardHighDeg = 2f,
                ToeOutwardDeg = 20f,
                ArmDownDeg = 52f,
                MinArchDeg = 14f,
                MaxArchDeg = 68f,
                UseTargetPlugAnchor = false,
                TargetPlugBaseWorld = Vector3.zero,
                TargetPlugAxisWorld = Vector3.up,
                PlugBaseEmbedMeters = 0.014f,
                TargetLowestButtY = -1f,
                MilltinaThighSurfaceVerts = null,
                ButtOnThighClearanceMeters = 0.002f
            };
        }

        public struct FrameDiag
        {
            public float ArchDeg;
            public float HipsY;
            public float HipsZ;
            public float UpperBackPosDriftMm;
            public float UpperBackRotDriftDeg;
            public float LeftFootPosDriftMm;
            public float RightFootPosDriftMm;
            public float LeftKneeFlexDeg;
            public float RightKneeFlexDeg;
            public float LeftLegReachRatio;
            public float RightLegReachRatio;
            public float LeftThighToArmGapMm;
            public float RightThighToArmGapMm;
            public float LeftThighToArmLatOffsetMm;
            public float RightThighToArmLatOffsetMm;
            public float ForearmContactAvgY;
            public float ThighContactAvgY;
            public Vector3 LeftKneeWorld;
            public Vector3 RightKneeWorld;
        }

        public GameObject PartnerRoot { get; private set; }
        public Animator PartnerAnimator { get; private set; }
        public SkinnedMeshRenderer[] PartnerRenderers { get; private set; }
        public Config ActiveConfig { get; private set; }

        public float NativeHeightM { get; private set; }
        public float MeasuredThighRadiusM { get; private set; }
        public float MeasuredThighDistalRadiusM { get; private set; }
        public float MeasuredForearmRadiusM { get; private set; }
        public float ThighLengthM { get; private set; }
        public float ShinLengthM { get; private set; }
        public float BackLengthM { get; private set; }

        public Vector3 FixedUpperBackPos { get; private set; }
        public Quaternion FixedUpperBackRot { get; private set; }
        public Vector3 CalibratedBaseHipsPos { get; private set; }
        public float NativeHipsPitchDeg => _nativeHipsPitchDeg;
        public Vector3 FixedNegXFootPos { get; private set; }
        public Vector3 FixedPosXFootPos { get; private set; }
        public Quaternion FixedNegXFootRot { get; private set; }
        public Quaternion FixedPosXFootRot { get; private set; }
        public Vector3 CalibratedCrotchApexWorld { get; private set; }
        public Vector3 CalibratedCrotchPlus3cmWorld { get; private set; }
        public float CalibratedCrotchApexZ { get; private set; }
        public float CalibratedLowestButtMinY { get; private set; }
        public Vector3 CalibratedButtWorstVert { get; private set; }
        public Vector3 CalibratedThighWorstVert { get; private set; }
        public float CalibratedButtToThighGapMm { get; private set; }
        public float SolvedMinArchDeg { get; private set; }
        public float SolvedPelvisTiltDeg { get; private set; }

        private Transform _hips;
        private Transform _spine;
        private Transform _chest;
        private Transform _upperChest;
        private Transform _upperBackAnchor;
        private Transform _neck;

        // Legs mapped by world X side in supine pose (-X leg rests on Milltina's -X/left forearm, +X leg on +X/right forearm)
        private Transform _negXUpperLeg, _negXKnee, _negXFoot, _negXToes;
        private Transform _posXUpperLeg, _posXKnee, _posXFoot, _posXToes;

        private Quaternion _baseHipsRot;
        private Quaternion _baseSpineRot;
        public struct GravitySpineAngles
        {
            public float HipsDeg;        // Exact world pitch below horizontal of Hips -> Spine (0 = flat horizontal)
            public float SpineDeg;       // Exact world pitch below horizontal of Spine -> Chest
            public float ChestDeg;       // Exact world pitch below horizontal of Chest -> UpperChest
            public float UpperChestDeg;  // Exact world pitch below horizontal of UpperChest -> Neck
        }

        private Quaternion _baseChestRot;
        private Quaternion _baseUpperChestRot;
        private Quaternion _baseNeckRot;
        private float _nativeHipsPitchDeg;
        private float _nativeSpinePitchDeg;
        private float _nativeChestPitchDeg;
        private float _nativeUpperChestPitchDeg;
        private float _nativeNeckPitchDeg;
        private Transform _pLUpperArm, _pRUpperArm;
        private Quaternion _baseLUpperArmRot, _baseRUpperArmRot;
        private int[][] _pelvisVertIndicesPerRenderer;
        private int[][] _backAndButtVertIndicesPerRenderer;
        private int[][] _armVertIndicesPerRenderer;

        private Quaternion _baseNegXUpperLegRot, _baseNegXKneeRot, _baseNegXFootLocalRot;
        private Quaternion _basePosXUpperLegRot, _basePosXKneeRot, _basePosXFootLocalRot;
        private Vector3 _negXThighDirBase, _negXShinDirBase, _negXLegFwdBase;
        private Vector3 _posXThighDirBase, _posXShinDirBase, _posXLegFwdBase;

        private Transform _cachedMillLShoulder, _cachedMillRShoulder;
        private Quaternion _baseMillLShoulderLocalRot, _baseMillRShoulderLocalRot;
        private Quaternion _lastSolvedMillLShoulderLocalRot, _lastSolvedMillRShoulderLocalRot;
        private bool _hasSolvedMillLShoulder, _hasSolvedMillRShoulder;

        public bool IsInitialized { get; private set; }

        /// <summary>
        /// Calibrates the supine partner's bone lengths, mesh thicknesses, fixed upper-back anchor,
        /// and fixed flat-on-floor foot anchors from Milltina's sampled forearm range.
        /// </summary>
        public void Initialize(
            GameObject partnerRoot,
            Vector3 milltinaLeftElbowAvg,
            Vector3 milltinaLeftHandAvg,
            Vector3 milltinaRightElbowAvg,
            Vector3 milltinaRightHandAvg,
            float milltinaForearmRadiusM,
            Config config)
        {
            if (partnerRoot == null) throw new ArgumentNullException(nameof(partnerRoot));
            PartnerRoot = partnerRoot;
            ActiveConfig = config;

            PartnerAnimator = partnerRoot.GetComponentInChildren<Animator>(true);
            if (PartnerAnimator == null || PartnerAnimator.avatar == null || !PartnerAnimator.avatar.isHuman)
                throw new InvalidOperationException("SupinePartnerForearmBridgeSolver requires a Humanoid Animator/Avatar on partner.");

            PartnerRenderers = partnerRoot.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            foreach (var smr in PartnerRenderers)
            {
                smr.forceMatrixRecalculationPerRender = true;
                smr.updateWhenOffscreen = true;
                smr.quality = SkinQuality.Bone4;
            }

            _hips = PartnerAnimator.GetBoneTransform(HumanBodyBones.Hips);
            _spine = PartnerAnimator.GetBoneTransform(HumanBodyBones.Spine);
            _chest = PartnerAnimator.GetBoneTransform(HumanBodyBones.Chest);
            _upperChest = PartnerAnimator.GetBoneTransform(HumanBodyBones.UpperChest);
            _neck = PartnerAnimator.GetBoneTransform(HumanBodyBones.Neck);
            // Anchor at the top of the upper back (Neck base / upper scapulae) so shoulder blades stay planted on floor
            // while thoracic-lumbar spine arches smoothly during hip lift.
            _upperBackAnchor = _neck != null ? _neck : (_upperChest != null ? _upperChest : _chest);

            Transform pLUpperLeg = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform pRUpperLeg = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            Transform pLKnee = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform pRKnee = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            Transform pLFoot = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform pRFoot = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightFoot);
            Transform pLToes = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftToes);
            Transform pRToes = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightToes);
            Transform pLUpperArm = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform pRUpperArm = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform pLLowerArm = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform pRLowerArm = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform pLHand = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform pRHand = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightHand);

            if (_hips == null || _spine == null || _chest == null ||
                pLUpperLeg == null || pRUpperLeg == null || pLKnee == null || pRKnee == null ||
                pLFoot == null || pRFoot == null)
            {
                throw new InvalidOperationException("Partner prefab is missing required Humanoid bones.");
            }

            // 1) Canonical upright orientation (+Y=head, +Z=front/toes) to capture exact floor-flat foot rotations
            partnerRoot.transform.position = Vector3.zero;
            partnerRoot.transform.rotation = Quaternion.identity;

            Vector3 natFwd = Vector3.forward;
            if (pLFoot != null && pLToes != null)
            {
                Vector3 ft = pLToes.position - pLFoot.position;
                ft.y = 0f;
                if (ft.sqrMagnitude > 1e-5f) natFwd = ft.normalized;
            }
            float natYawDeg = Mathf.Atan2(natFwd.x, natFwd.z) * Mathf.Rad2Deg;
            Quaternion uprightToCanonical = Quaternion.AngleAxis(-natYawDeg, Vector3.up);
            partnerRoot.transform.rotation = uprightToCanonical;

            // Measure upright height and exact sole offset below Foot bone while standing flat on floor
            var tmpBake = new Mesh();
            try
            {
            Vector3 upMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 upMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            float footSoleBelowAnkleY = 0.075f;
            {
                float lAnkleY = pLFoot.position.y;
                float rAnkleY = pRFoot.position.y;
                float minFootMeshY = float.MaxValue;
                foreach (var s in PartnerRenderers)
                {
                    var verts = BakeWorldVerts(s, tmpBake);
                    for (int i = 0; i < verts.Length; i++)
                    {
                        Vector3 v = verts[i];
                        upMin = Vector3.Min(upMin, v);
                        upMax = Vector3.Max(upMax, v);
                        if (v.y < minFootMeshY) minFootMeshY = v.y;
                    }
                }
                NativeHeightM = upMax.y - upMin.y;
                if (minFootMeshY < float.MaxValue)
                    footSoleBelowAnkleY = Mathf.Clamp(0.5f * (lAnkleY + rAnkleY) - minFootMeshY, 0.03f, 0.14f);
            }

            // Capture flat-on-floor upright foot rotations (facing +Z); turning 180 deg around +Y faces -Z (away from torso in supine!)
            Quaternion uprightLFootRot = pLFoot.rotation;
            Quaternion uprightRFootRot = pRFoot.rotation;

            // 2) Rotate partner into SUPINE pose: +Z=head/neck, +Y=belly/front, -Z=legs/feet
            Quaternion supineRot = Quaternion.AngleAxis(180f, Vector3.up) * Quaternion.AngleAxis(-90f, Vector3.right) * uprightToCanonical;
            partnerRoot.transform.rotation = supineRot;
            if (_neck != null && _neck.position.z < _hips.position.z)
                partnerRoot.transform.rotation = Quaternion.AngleAxis(180f, Vector3.up) * partnerRoot.transform.rotation;

            // Relax arms down along torso on floor
            PoseSupineArmRelaxed(pLUpperArm, pLLowerArm, pLHand, config.ArmDownDeg);
            PoseSupineArmRelaxed(pRUpperArm, pRLowerArm, pRHand, config.ArmDownDeg);
            _pLUpperArm = pLUpperArm;
            _pRUpperArm = pRUpperArm;
            _baseLUpperArmRot = pLUpperArm != null ? pLUpperArm.rotation : Quaternion.identity;
            _baseRUpperArmRot = pRUpperArm != null ? pRUpperArm.rotation : Quaternion.identity;

            // Identify -X vs +X leg in supine space automatically
            bool leftIsNegX = pLUpperLeg.position.x < pRUpperLeg.position.x;
            _negXUpperLeg = leftIsNegX ? pLUpperLeg : pRUpperLeg;
            _negXKnee     = leftIsNegX ? pLKnee     : pRKnee;
            _negXFoot     = leftIsNegX ? pLFoot     : pRFoot;
            _negXToes     = leftIsNegX ? pLToes     : pRToes;
            _posXUpperLeg = leftIsNegX ? pRUpperLeg : pLUpperLeg;
            _posXKnee     = leftIsNegX ? pRKnee     : pLKnee;
            _posXFoot     = leftIsNegX ? pRFoot     : pLFoot;
            _posXToes     = leftIsNegX ? pRToes     : pLToes;

            Quaternion uprightNegXFootRot = leftIsNegX ? uprightLFootRot : uprightRFootRot;
            Quaternion uprightPosXFootRot = leftIsNegX ? uprightRFootRot : uprightLFootRot;

            // Floor-flat foot rotations: toes point toward -Z, fanned slightly outward by toeOutwardDeg
            FixedNegXFootRot = Quaternion.AngleAxis(180f + config.ToeOutwardDeg, Vector3.up) * uprightNegXFootRot;
            FixedPosXFootRot = Quaternion.AngleAxis(180f - config.ToeOutwardDeg, Vector3.up) * uprightPosXFootRot;

            // Cache pelvis/hips-weighted vertices, torso/back+butt vertices, and arm vertices
            _pelvisVertIndicesPerRenderer = new int[PartnerRenderers.Length][];
            _backAndButtVertIndicesPerRenderer = new int[PartnerRenderers.Length][];
            _armVertIndicesPerRenderer = new int[PartnerRenderers.Length][];
            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                var smr = PartnerRenderers[ri];
                var idxs = new System.Collections.Generic.List<int>();
                var backIdxs = new System.Collections.Generic.List<int>();
                var armIdxs = new System.Collections.Generic.List<int>();
                if (smr != null && smr.sharedMesh != null)
                {
                    var bones = smr.bones;
                    var pelvisBoneSet = new System.Collections.Generic.HashSet<int>();
                    var torsoBoneSet = new System.Collections.Generic.HashSet<int>();
                    var armBoneSet = new System.Collections.Generic.HashSet<int>();
                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        Transform b = bones[bi];
                        if (b == _hips || b == _spine || b == _negXUpperLeg || b == _posXUpperLeg)
                            pelvisBoneSet.Add(bi);
                        if (b == _hips || b == _spine || b == _chest || b == _upperChest || b == _neck)
                            torsoBoneSet.Add(bi);
                        if (b == pLUpperArm || b == pLLowerArm || b == pLHand ||
                            b == pRUpperArm || b == pRLowerArm || b == pRHand)
                            armBoneSet.Add(bi);
                    }
                    var bws = smr.sharedMesh.boneWeights;
                    for (int vi = 0; vi < bws.Length; vi++)
                    {
                        var bw = bws[vi];
                        float wHips =
                            (bw.boneIndex0 >= 0 && bones[bw.boneIndex0] == _hips ? bw.weight0 : 0f) +
                            (bw.boneIndex1 >= 0 && bones[bw.boneIndex1] == _hips ? bw.weight1 : 0f) +
                            (bw.boneIndex2 >= 0 && bones[bw.boneIndex2] == _hips ? bw.weight2 : 0f) +
                            (bw.boneIndex3 >= 0 && bones[bw.boneIndex3] == _hips ? bw.weight3 : 0f);
                        float wPelvis =
                            (pelvisBoneSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                            (pelvisBoneSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                            (pelvisBoneSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                            (pelvisBoneSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wTorsoOnly =
                            (torsoBoneSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                            (torsoBoneSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                            (torsoBoneSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                            (torsoBoneSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wArm =
                            (armBoneSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                            (armBoneSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                            (armBoneSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                            (armBoneSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wHips >= 0.25f || wPelvis >= 0.65f)
                            idxs.Add(vi);
                        if (wTorsoOnly >= 0.60f)
                            backIdxs.Add(vi);
                        if (wArm >= 0.50f)
                            armIdxs.Add(vi);
                    }
                }
                _pelvisVertIndicesPerRenderer[ri] = idxs.ToArray();
                _backAndButtVertIndicesPerRenderer[ri] = backIdxs.ToArray();
                _armVertIndicesPerRenderer[ri] = armIdxs.ToArray();
            }

            // Record canonical supine base bone rotations & exact native spine segment pitches (+deg = sloping down toward -Y as +Z increases)
            _baseHipsRot = _hips.rotation;
            _baseSpineRot = _spine.rotation;
            _baseChestRot = _chest.rotation;
            _baseUpperChestRot = _upperChest != null ? _upperChest.rotation : _chest.rotation;
            _baseNeckRot = _neck != null ? _neck.rotation : _baseUpperChestRot;

            static float MeasureSegPitchDownDeg(Vector3 fromPos, Vector3 toPos)
            {
                Vector3 d = toPos - fromPos;
                if (d.z < 1e-4f && Mathf.Abs(d.y) < 1e-4f) return 0f;
                return Mathf.Atan2(-d.y, Mathf.Max(1e-4f, d.z)) * Mathf.Rad2Deg;
            }
            _nativeHipsPitchDeg = MeasureSegPitchDownDeg(_hips.position, _spine.position);
            _nativeSpinePitchDeg = MeasureSegPitchDownDeg(_spine.position, _chest.position);
            Transform chestNext = _upperChest != null ? _upperChest : (_neck != null ? _neck : _chest);
            _nativeChestPitchDeg = chestNext != _chest ? MeasureSegPitchDownDeg(_chest.position, chestNext.position) : _nativeSpinePitchDeg;
            _nativeUpperChestPitchDeg = (_upperChest != null && _neck != null)
                ? MeasureSegPitchDownDeg(_upperChest.position, _neck.position)
                : _nativeChestPitchDeg;
            _nativeNeckPitchDeg = _nativeUpperChestPitchDeg;

            _baseNegXUpperLegRot = _negXUpperLeg.rotation;
            _baseNegXKneeRot = _negXKnee.rotation;
            _baseNegXFootLocalRot = _negXFoot.localRotation;
            _basePosXUpperLegRot = _posXUpperLeg.rotation;
            _basePosXKneeRot = _posXKnee.rotation;
            _basePosXFootLocalRot = _posXFoot.localRotation;

            _negXThighDirBase = (_negXKnee.position - _negXUpperLeg.position).normalized;
            _negXShinDirBase  = (_negXFoot.position - _negXKnee.position).normalized;
            _posXThighDirBase = (_posXKnee.position - _posXUpperLeg.position).normalized;
            _posXShinDirBase  = (_posXFoot.position - _posXKnee.position).normalized;
            // In flat supine, anatomical anterior (kneecap / shin front) faces +Y
            _negXLegFwdBase = Vector3.up;
            _posXLegFwdBase = Vector3.up;

            ThighLengthM = 0.5f * (Vector3.Distance(_negXUpperLeg.position, _negXKnee.position) +
                                   Vector3.Distance(_posXUpperLeg.position, _posXKnee.position));
            ShinLengthM  = 0.5f * (Vector3.Distance(_negXKnee.position, _negXFoot.position) +
                                   Vector3.Distance(_posXKnee.position, _posXFoot.position));
            BackLengthM  = Vector3.Distance(_hips.position, _upperBackAnchor.position);

            // 3) Bake supine mesh to measure exact upper-back floor thickness & tapered thigh underside radii (proximal vs distal)
            float upperBackMinY = float.MaxValue;
            float thighProxRadius = 0.068f;
            float thighDistRadius = 0.050f;
            {
                Vector3 ubPos = _upperBackAnchor.position;
                Vector3 hipMid = 0.5f * (_negXUpperLeg.position + _posXUpperLeg.position);
                Vector3 kneeMid = 0.5f * (_negXKnee.position + _posXKnee.position);
                float zSpan = Mathf.Abs(hipMid.z - kneeMid.z);
                float zThighLo = Mathf.Min(hipMid.z, kneeMid.z) + 0.10f * zSpan;
                float zThighHi = Mathf.Max(hipMid.z, kneeMid.z) - 0.12f * zSpan;
                float maxProxDrop = 0f, maxDistDrop = 0f;

                foreach (var s in PartnerRenderers)
                {
                    var verts = BakeWorldVerts(s, tmpBake);
                    for (int i = 0; i < verts.Length; i++)
                    {
                        Vector3 v = verts[i];
                        // Upper back / shoulder blades zone around _upperBackAnchor.z
                        if (Mathf.Abs(v.z - ubPos.z) < 0.16f && Mathf.Abs(v.x - ubPos.x) < 0.24f)
                        {
                            if (v.y < upperBackMinY) upperBackMinY = v.y;
                        }
                        // Tapered thigh underside radius (proximal t=0.20..0.45 vs distal t=0.55..0.85)
                        if (v.z >= zThighLo && v.z <= zThighHi)
                        {
                            Transform ul = v.x < ubPos.x ? _negXUpperLeg : _posXUpperLeg;
                            Transform kn = v.x < ubPos.x ? _negXKnee : _posXKnee;
                            Vector3 seg = kn.position - ul.position;
                            float tSeg = Mathf.Clamp01(Vector3.Dot(v - ul.position, seg) / Mathf.Max(1e-5f, seg.sqrMagnitude));
                            Vector3 onAxis = ul.position + seg * tSeg;
                            float drop = onAxis.y - v.y;
                            float lat = Mathf.Abs(v.x - onAxis.x);
                            if (lat < 0.045f && drop > 0.02f && drop < 0.13f)
                            {
                                if (tSeg >= 0.20f && tSeg <= 0.45f && drop > maxProxDrop) maxProxDrop = drop;
                                if (tSeg >= 0.55f && tSeg <= 0.85f && drop > maxDistDrop) maxDistDrop = drop;
                            }
                        }
                    }
                }
                if (maxProxDrop > 0.03f) thighProxRadius = maxProxDrop;
                if (maxDistDrop > 0.025f) thighDistRadius = maxDistDrop;
            }

            MeasuredThighRadiusM = config.ThighRadiusMeters > 0.01f ? config.ThighRadiusMeters : thighProxRadius;
            MeasuredThighDistalRadiusM = config.ThighRadiusMeters > 0.01f ? config.ThighRadiusMeters * 0.78f : thighDistRadius;
            MeasuredForearmRadiusM = milltinaForearmRadiusM > 0.01f ? milltinaForearmRadiusM : config.ForearmRadiusMeters;

            // Ground upper back to exact floor y = 0.000m
            float groundShiftY = upperBackMinY < float.MaxValue ? -upperBackMinY : 0f;

            // 4) Compute world X/Z placement relative to Milltina's average forearm contact points
            Vector3 mArmMidL = Vector3.Lerp(milltinaLeftElbowAvg, milltinaLeftHandAvg, config.ForearmContactT);
            Vector3 mArmMidR = Vector3.Lerp(milltinaRightElbowAvg, milltinaRightHandAvg, config.ForearmContactT);
            Vector3 mArmCenter = 0.5f * (mArmMidL + mArmMidR);
            float mElbowZ = 0.5f * (milltinaLeftElbowAvg.z + milltinaRightElbowAvg.z);

            float targetHipsZ = mArmCenter.z + config.HipsZOffsetFromArmMid;
            Vector3 initialShift = new Vector3(
                mArmCenter.x - _hips.position.x,
                groundShiftY,
                targetHipsZ - _hips.position.z);
            partnerRoot.transform.position += initialShift;

            FixedUpperBackPos = _upperBackAnchor.position;
            FixedUpperBackRot = _upperBackAnchor.rotation;

            // Compute planted foot world positions on floor (symmetric about mArmCenter.x, clear of Milltina's legs)
            float armHalfW = 0.5f * Mathf.Abs(mArmMidR.x - mArmMidL.x);
            float footHalfX = config.FootSpreadHalfX > 0.05f
                ? config.FootSpreadHalfX
                : Mathf.Max(0.28f, armHalfW + 0.11f);
            float footZ = mElbowZ + config.FootZOffsetFromElbow;

            // Ensure foot is safely reachable from nominal hips position even at peak bridge lift
            float minReachZ = _hips.position.z - (ThighLengthM + ShinLengthM) * 0.72f;
            float maxReachZ = _hips.position.z - (ThighLengthM + ShinLengthM) * 0.25f;
            footZ = Mathf.Clamp(footZ, minReachZ, maxReachZ);

            FixedNegXFootPos = new Vector3(mArmCenter.x - footHalfX, footSoleBelowAnkleY, footZ);
            FixedPosXFootPos = new Vector3(mArmCenter.x + footHalfX, footSoleBelowAnkleY, footZ);

            SolvedMinArchDeg = config.MinArchDeg;

            // 4b) Optional exact 3D alignment to reference plug root (crotch apex + 3.0cm embeds plug base by PlugBaseEmbedMeters)
            //     AND lowest-phase butt surface resting flush on Milltina's seated thigh surface.
            if (config.UseTargetPlugAnchor)
            {
                bool hasThighVerts = config.MilltinaThighSurfaceVerts != null && config.MilltinaThighSurfaceVerts.Length > 0;
                Vector3 plugAxis = config.TargetPlugAxisWorld.sqrMagnitude > 1e-5f ? config.TargetPlugAxisWorld.normalized : Vector3.up;
                // Target skin point on crotch+3cm so the plug base sits PlugBaseEmbedMeters inside the skin (zero floating gap)
                Vector3 targetSkinPoint = config.TargetPlugBaseWorld + plugAxis * Mathf.Max(0f, config.PlugBaseEmbedMeters);
                float centerX = targetSkinPoint.x;
                float targetPlugY = targetSkinPoint.y;

                // Helper: given pelvisTiltDeg, solve archDeg so CrotchPlus3cm.y == targetSkinPoint.y,
                // then align X/Z so CrotchPlus3cm.(x,z) == targetSkinPoint.(x,z), and return butt-to-thigh gap (meters).
                float SolveForPelvisTilt(float pelvisTiltDeg, out float solvedArch, out Vector3 solvedCrotch3, out float solvedButtGap)
                {
                    SolvedPelvisTiltDeg = pelvisTiltDeg;
                    // Binary search archDeg in [0 .. MaxArchDeg] to hit CrotchPlus3cm.y == targetPlugY
                    float aLo = 0f;
                    float aHi = Mathf.Max(config.MaxArchDeg, 68f);
                    for (int iter = 0; iter < 13; iter++)
                    {
                        float aMid = 0.5f * (aLo + aHi);
                        ApplyBridgeAndLegs(aMid, config.KneeOutwardDeg);
                        MeasureCrotchPlus3cmAndButt(tmpBake, out _, out Vector3 c3, out _);
                        if (c3.y < targetPlugY) aLo = aMid;
                        else aHi = aMid;
                    }
                    solvedArch = 0.5f * (aLo + aHi);

                    // Align X & Z strictly to targetSkinPoint (X, Z) and re-anchor feet
                    for (int pass = 0; pass < 3; pass++)
                    {
                        ApplyBridgeAndLegs(solvedArch, config.KneeOutwardDeg);
                        MeasureCrotchPlus3cmAndButt(tmpBake, out _, out Vector3 c3XZ, out _);
                        Vector3 shiftXZ = new Vector3(
                            targetSkinPoint.x - c3XZ.x,
                            0f,
                            targetSkinPoint.z - c3XZ.z);
                        partnerRoot.transform.position += shiftXZ;
                        FixedUpperBackPos += shiftXZ;
                    }
                    float targetFootZ = _hips.position.z - (ThighLengthM + ShinLengthM) * 0.50f;
                    float clampedFootZ = Mathf.Clamp(mElbowZ + config.FootZOffsetFromElbow, _hips.position.z - (ThighLengthM + ShinLengthM) * 0.72f, targetFootZ + 0.08f);
                    FixedNegXFootPos = new Vector3(centerX - footHalfX, footSoleBelowAnkleY, clampedFootZ);
                    FixedPosXFootPos = new Vector3(centerX + footHalfX, footSoleBelowAnkleY, clampedFootZ);
                    footZ = clampedFootZ;

                    ApplyBridgeAndLegs(solvedArch, config.KneeOutwardDeg);
                    MeasureCrotchPlus3cmAndButt(tmpBake, out _, out solvedCrotch3, out _);
                    solvedButtGap = hasThighVerts
                        ? MeasureButtToMilltinaThighMinGapM(tmpBake, config.MilltinaThighSurfaceVerts)
                        : (MeasureButtMinY(tmpBake) - config.TargetLowestButtY);
                    return solvedButtGap;
                }

                // Outer search over pelvis tilt [-42 .. +20 deg] so BOTH hold simultaneously at the lowest pose:
                //   (1) CrotchPlus3cm == TargetPlugBaseWorld (3D X, Y, Z exact to < 1mm)
                //   (2) Partner butt underside rests cleanly onto Milltina's mid-thigh surface (LowestButtMinY == TargetLowestButtY)
                float targetButtY = config.TargetLowestButtY > 0.05f ? config.TargetLowestButtY : 0.155f;
                float bestTilt = -18f, bestArch = 36f, bestScore = float.MaxValue;
                const int tiltSteps = 16;
                float prevT = -42f;
                SolveForPelvisTilt(prevT, out float pa0, out Vector3 pc0, out _);
                float prevErr = MeasureButtMinY(tmpBake) - targetButtY;
                bestTilt = prevT; bestArch = pa0;
                bestScore = Mathf.Abs(prevErr) + Mathf.Abs(pc0.y - targetPlugY) * 3f;

                bool foundRoot = false;
                float rootLoT = prevT, rootHiT = prevT, rootLoErr = prevErr;
                for (int s = 1; s <= tiltSteps; s++)
                {
                    float tDeg = Mathf.Lerp(-42f, 20f, (float)s / tiltSteps);
                    SolveForPelvisTilt(tDeg, out float aS, out Vector3 cS, out _);
                    float buttY = MeasureButtMinY(tmpBake);
                    float err = buttY - targetButtY;
                    float score = Mathf.Abs(err) + Mathf.Abs(cS.y - targetPlugY) * 3f;
                    if (score < bestScore) { bestScore = score; bestTilt = tDeg; bestArch = aS; }
                    if (!foundRoot && ((prevErr <= 0f && err >= 0f) || (prevErr >= 0f && err <= 0f)))
                    {
                        foundRoot = true;
                        rootLoT = prevT; rootHiT = tDeg; rootLoErr = prevErr;
                    }
                    prevT = tDeg; prevErr = err;
                }

                if (foundRoot)
                {
                    float t0 = rootLoT, t1 = rootHiT, e0 = rootLoErr;
                    for (int iter = 0; iter < 8; iter++)
                    {
                        float tm = 0.5f * (t0 + t1);
                        SolveForPelvisTilt(tm, out float am, out _, out _);
                        float em = MeasureButtMinY(tmpBake) - targetButtY;
                        bestTilt = tm; bestArch = am;
                        if ((e0 <= 0f && em <= 0f) || (e0 >= 0f && em >= 0f)) { t0 = tm; e0 = em; }
                        else { t1 = tm; }
                    }
                }

                // Final exact settle + X/Z polish so CrotchPlus3 == targetSkinPoint (0, 0, 0)mm
                SolveForPelvisTilt(bestTilt, out bestArch, out _, out _);
                for (int pass = 0; pass < 3; pass++)
                {
                    ApplyBridgeAndLegs(bestArch, config.KneeOutwardDeg);
                    MeasureCrotchPlus3cmAndButt(tmpBake, out _, out Vector3 c3Fix, out _);
                    Vector3 shiftXZ = new Vector3(
                        targetSkinPoint.x - c3Fix.x,
                        0f,
                        targetSkinPoint.z - c3Fix.z);
                    partnerRoot.transform.position += shiftXZ;
                    FixedUpperBackPos += shiftXZ;
                }
                SolvedPelvisTiltDeg = bestTilt;
                SolvedMinArchDeg = bestArch;
                config.MinArchDeg = SolvedMinArchDeg;
                ActiveConfig = config;
            }

            // Fine-tune planted foot Y via actual posed BakeMesh so sole sits flush at y = 0.000m
            ApplyBridgeAndLegs(SolvedMinArchDeg, config.KneeOutwardDeg);
            CalibratedBaseHipsPos = _hips.position;
            float posedFootMinY = float.MaxValue;
            float footCenterX = 0.5f * (FixedNegXFootPos.x + FixedPosXFootPos.x);
            foreach (var s in PartnerRenderers)
            {
                var verts = BakeWorldVerts(s, tmpBake);
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 v = verts[i];
                    if (Mathf.Abs(v.z - footZ) < 0.18f && Mathf.Abs(Mathf.Abs(v.x - footCenterX) - footHalfX) < 0.14f)
                    {
                        if (v.y < posedFootMinY) posedFootMinY = v.y;
                    }
                }
            }
            if (posedFootMinY < float.MaxValue && Mathf.Abs(posedFootMinY) < 0.08f)
            {
                FixedNegXFootPos = new Vector3(FixedNegXFootPos.x, FixedNegXFootPos.y - posedFootMinY, FixedNegXFootPos.z);
                FixedPosXFootPos = new Vector3(FixedPosXFootPos.x, FixedPosXFootPos.y - posedFootMinY, FixedPosXFootPos.z);
            }

            // Record final calibrated crotch apex, crotch+3cm, lowest butt height, and exact butt-to-thigh surface clearance at SolvedMinArchDeg
            ApplyBridgeAndLegs(SolvedMinArchDeg, config.KneeOutwardDeg);
            MeasureCrotchPlus3cmAndButt(tmpBake, out Vector3 finalApexW, out Vector3 finalCrotch3W, out float finalButtY);
            CalibratedCrotchApexWorld = finalApexW;
            CalibratedCrotchApexZ = finalApexW.z;
            CalibratedCrotchPlus3cmWorld = finalCrotch3W;
            CalibratedLowestButtMinY = finalButtY;
            if (config.MilltinaThighSurfaceVerts != null && config.MilltinaThighSurfaceVerts.Length > 0)
            {
                CalibratedButtToThighGapMm = MeasureButtToMilltinaThighMinGapM(
                    tmpBake, config.MilltinaThighSurfaceVerts, out Vector3 wButt, out Vector3 wThigh) * 1000f;
                CalibratedButtWorstVert = wButt;
                CalibratedThighWorstVert = wThigh;
            }

            IsInitialized = true;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpBake);
            }
        }

        /// <summary>
        /// Solves the supine partner's bridge arch & 2-bone leg IK for the current frame so both thighs
        /// rest cleanly on Milltina's live forearms while upper back and both planted feet remain strictly fixed.
        /// </summary>
        public FrameDiag StepPose(Animator milltinaAnimator)
        {
            if (!IsInitialized) throw new InvalidOperationException("SupinePartnerForearmBridgeSolver is not initialized.");
            if (milltinaAnimator == null) throw new ArgumentNullException(nameof(milltinaAnimator));
            EnsureHandSkinCache(milltinaAnimator);

            Transform mLElbow = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform mLHand  = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform mRElbow = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform mRHand  = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightHand);
            if (mLElbow == null || mLHand == null || mRElbow == null || mRHand == null)
                throw new InvalidOperationException("Milltina Animator is missing forearm/hand bones.");

            // Map Milltina's -X forearm vs +X forearm automatically
            bool leftArmIsNegX = mLElbow.position.x < mRElbow.position.x;
            Vector3 negArmA = leftArmIsNegX ? mLElbow.position : mRElbow.position;
            Vector3 negArmB = leftArmIsNegX ? mLHand.position  : mRHand.position;
            Vector3 posArmA = leftArmIsNegX ? mRElbow.position : mLElbow.position;
            Vector3 posArmB = leftArmIsNegX ? mRHand.position  : mLHand.position;

            return StepPoseFromForearmSegments(negArmA, negArmB, posArmA, posArmB);
        }

        public FrameDiag StepPoseFromForearmSegments(
            Vector3 negArmElbow, Vector3 negArmHand,
            Vector3 posArmElbow, Vector3 posArmHand)
        {
            // Coupled 1D bridge-lift parameter lift01 in [0, 1]:
            //   lift01 = 0 -> low hips (MinArchDeg), thighs relaxed wider open (KneeOutwardDeg)
            //   lift01 = 1 -> high hips (MaxArchDeg), knees drawn upward (KneeOutwardHighDeg)
            // Strictly increases thigh underside height monotonically across the full forearm stroke.
            const int scanSteps = 24;
            float prevU = 0f;
            float prevGap = EvalAvgGapAtLift(prevU, negArmElbow, negArmHand, posArmElbow, posArmHand);
            float bestU = prevU;
            float bestAbsGap = Mathf.Abs(prevGap);
            bool foundRoot = false;
            float rootLo = 0f, rootHi = 1f;
            float rootLoGap = prevGap;

            for (int s = 1; s <= scanSteps; s++)
            {
                float u = (float)s / scanSteps;
                float g = EvalAvgGapAtLift(u, negArmElbow, negArmHand, posArmElbow, posArmHand);
                float absG = Mathf.Abs(g);
                if (absG < bestAbsGap)
                {
                    bestAbsGap = absG;
                    bestU = u;
                }
                if (!foundRoot && ((prevGap <= 0f && g >= 0f) || (prevGap >= 0f && g <= 0f)))
                {
                    foundRoot = true;
                    rootLo = prevU;
                    rootHi = u;
                    rootLoGap = prevGap;
                }
                prevU = u;
                prevGap = g;
            }

            if (foundRoot)
            {
                float u0 = rootLo, u1 = rootHi;
                float g0 = rootLoGap;
                for (int iter = 0; iter < 14; iter++)
                {
                    float mid = 0.5f * (u0 + u1);
                    float gm = EvalAvgGapAtLift(mid, negArmElbow, negArmHand, posArmElbow, posArmHand);
                    bestU = mid;
                    if ((g0 <= 0f && gm <= 0f) || (g0 >= 0f && gm >= 0f))
                    {
                        u0 = mid;
                        g0 = gm;
                    }
                    else
                    {
                        u1 = mid;
                    }
                }
            }

            float finalArch = Mathf.Lerp(ActiveConfig.MinArchDeg, ActiveConfig.MaxArchDeg, bestU);
            float finalKneeOut = Mathf.Lerp(ActiveConfig.KneeOutwardDeg, ActiveConfig.KneeOutwardHighDeg, bestU);
            ApplyBridgeAndLegs(finalArch, finalKneeOut);

            EvaluateThighForearmContact(_negXUpperLeg.position, _negXKnee.position, negArmElbow, negArmHand,
                out float finalGapNeg, out float latNeg, out float armYNeg, out float thighYNeg);
            EvaluateThighForearmContact(_posXUpperLeg.position, _posXKnee.position, posArmElbow, posArmHand,
                out float finalGapPos, out float latPos, out float armYPos, out float thighYPos);

            float negFlex = ComputeKneeFlexDeg(_negXUpperLeg.position, _negXKnee.position, _negXFoot.position);
            float posFlex = ComputeKneeFlexDeg(_posXUpperLeg.position, _posXKnee.position, _posXFoot.position);
            float negReach = Vector3.Distance(_negXUpperLeg.position, FixedNegXFootPos) / Mathf.Max(1e-4f, ThighLengthM + ShinLengthM);
            float posReach = Vector3.Distance(_posXUpperLeg.position, FixedPosXFootPos) / Mathf.Max(1e-4f, ThighLengthM + ShinLengthM);

            return new FrameDiag
            {
                ArchDeg = finalArch,
                HipsY = _hips.position.y,
                HipsZ = _hips.position.z,
                UpperBackPosDriftMm = Vector3.Distance(_upperBackAnchor.position, FixedUpperBackPos) * 1000f,
                UpperBackRotDriftDeg = Quaternion.Angle(_upperBackAnchor.rotation, FixedUpperBackRot),
                LeftFootPosDriftMm = Vector3.Distance(_posXFoot.position, FixedPosXFootPos) * 1000f,
                RightFootPosDriftMm = Vector3.Distance(_negXFoot.position, FixedNegXFootPos) * 1000f,
                LeftKneeFlexDeg = posFlex,
                RightKneeFlexDeg = negFlex,
                LeftLegReachRatio = posReach,
                RightLegReachRatio = negReach,
                LeftThighToArmGapMm = finalGapPos * 1000f,
                RightThighToArmGapMm = finalGapNeg * 1000f,
                LeftThighToArmLatOffsetMm = latPos * 1000f,
                RightThighToArmLatOffsetMm = latNeg * 1000f,
                ForearmContactAvgY = 0.5f * (armYNeg + armYPos),
                ThighContactAvgY = 0.5f * (thighYNeg + thighYPos),
                LeftKneeWorld = _posXKnee.position,
                RightKneeWorld = _negXKnee.position
            };
        }

        private float EvalAvgGapAtLift(
            float lift01,
            Vector3 negArmElbow, Vector3 negArmHand,
            Vector3 posArmElbow, Vector3 posArmHand)
        {
            float archDeg = Mathf.Lerp(ActiveConfig.MinArchDeg, ActiveConfig.MaxArchDeg, lift01);
            float kneeOutDeg = Mathf.Lerp(ActiveConfig.KneeOutwardDeg, ActiveConfig.KneeOutwardHighDeg, lift01);
            ApplyBridgeAndLegs(archDeg, kneeOutDeg);
            EvaluateThighForearmContact(_negXUpperLeg.position, _negXKnee.position, negArmElbow, negArmHand,
                out float gapNeg, out _, out _, out _);
            EvaluateThighForearmContact(_posXUpperLeg.position, _posXKnee.position, posArmElbow, posArmHand,
                out float gapPos, out _, out _, out _);
            return 0.5f * (gapNeg + gapPos);
        }

        /// <summary>
        /// Explicitly poses the supine partner at the calibrated lowest resting pose (butt on Milltina's thigh,
        /// crotch apex + 3cm aligned to target plug base, upper back & feet fixed on floor).
        /// </summary>
        public void ApplyLowestPose()
        {
            if (!IsInitialized) throw new InvalidOperationException("SupinePartnerForearmBridgeSolver is not initialized.");
            ApplyBridgeAndLegs(SolvedMinArchDeg, ActiveConfig.KneeOutwardDeg);
        }

        /// <summary>
        /// Statelessly poses the supine partner at SolvedMinArchDeg + SolvedPelvisTiltDeg shifted along +Z by
        /// <paramref name="worldShiftZ"/> (away from Milltina's torso) with both legs naturally EXTENDED outward
        /// (foot soles NOT planted flat on the floor; heels/calves gently floor-grounded at <paramref name="heelTargetFloorY"/>).
        /// Does not mutate FixedUpperBackPos or affect existing ApplyLowestPose / StepPose callers.
        /// </summary>
        public void ApplyExtendedLegsPose(
            float legSpreadDeg,
            float worldShiftZ,
            float kneeFlexDeg,
            float heelTargetFloorY,
            out float legMinY,
            Mesh reusableBakeMesh = null,
            float archDeltaDeg = 0f)
        {
            if (!IsInitialized) throw new InvalidOperationException("SupinePartnerForearmBridgeSolver is not initialized.");

            float archDeg = Mathf.Clamp(SolvedMinArchDeg + archDeltaDeg, 10f, 65f);
            if (_neck != null && _upperChest != null)
            {
                _hips.rotation = Quaternion.AngleAxis(archDeg * 1.12f + SolvedPelvisTiltDeg, Vector3.right) * _baseHipsRot;
                _spine.rotation = Quaternion.AngleAxis(archDeg * 1.00f, Vector3.right) * _baseSpineRot;
                _chest.rotation = Quaternion.AngleAxis(archDeg * 0.72f, Vector3.right) * _baseChestRot;
                _upperChest.rotation = Quaternion.AngleAxis(archDeg * 0.28f, Vector3.right) * _baseUpperChestRot;
                _neck.rotation = FixedUpperBackRot;
            }
            else if (_upperChest != null)
            {
                _hips.rotation = Quaternion.AngleAxis(archDeg * 1.15f + SolvedPelvisTiltDeg, Vector3.right) * _baseHipsRot;
                _spine.rotation = Quaternion.AngleAxis(archDeg * 0.95f, Vector3.right) * _baseSpineRot;
                _chest.rotation = Quaternion.AngleAxis(archDeg * 0.62f, Vector3.right) * _baseChestRot;
                _upperChest.rotation = FixedUpperBackRot;
            }
            else
            {
                _hips.rotation = Quaternion.AngleAxis(archDeg * 1.12f + SolvedPelvisTiltDeg, Vector3.right) * _baseHipsRot;
                _spine.rotation = Quaternion.AngleAxis(archDeg * 0.72f, Vector3.right) * _baseSpineRot;
                _chest.rotation = FixedUpperBackRot;
            }

            if (_pLUpperArm != null) _pLUpperArm.rotation = _baseLUpperArmRot;
            if (_pRUpperArm != null) _pRUpperArm.rotation = _baseRUpperArmRot;

            Vector3 targetUpperBackPos = FixedUpperBackPos + new Vector3(0f, 0f, worldShiftZ);
            Vector3 upperBackDrift = targetUpperBackPos - _upperBackAnchor.position;
            _hips.position += upperBackDrift;

            float spreadRad = Mathf.Clamp(legSpreadDeg, 4f, 65f) * Mathf.Deg2Rad;
            float flexRad = Mathf.Clamp(kneeFlexDeg, 1f, 82f) * Mathf.Deg2Rad;

            void PoseBothExtendedLegs(float ankleY)
            {
                PoseSingleExtendedLeg(
                    _negXUpperLeg, _negXKnee, _negXFoot,
                    _baseNegXUpperLegRot, _baseNegXKneeRot, _baseNegXFootLocalRot,
                    _negXThighDirBase, _negXShinDirBase, _negXLegFwdBase,
                    sideSign: -1f, spreadRad: spreadRad, flexRad: flexRad, targetAnkleY: ankleY);

                PoseSingleExtendedLeg(
                    _posXUpperLeg, _posXKnee, _posXFoot,
                    _basePosXUpperLegRot, _basePosXKneeRot, _basePosXFootLocalRot,
                    _posXThighDirBase, _posXShinDirBase, _posXLegFwdBase,
                    sideSign: +1f, spreadRad: spreadRad, flexRad: flexRad, targetAnkleY: ankleY);
            }

            Mesh tmp = reusableBakeMesh ?? new Mesh();
            legMinY = 0f;
            try
            {
                float ankleY = Mathf.Clamp(heelTargetFloorY + 0.066f, 0.045f, 0.520f);
                for (int pass = 0; pass < 3; pass++)
                {
                    PoseBothExtendedLegs(ankleY);
                    float measuredMinY = float.MaxValue;
                    float legZoneMaxZ = _hips.position.z - 0.12f;
                    foreach (var s in PartnerRenderers)
                    {
                        if (s == null || !s.enabled || s.sharedMesh == null) continue;
                        var verts = BakeWorldVerts(s, tmp);
                        for (int i = 0; i < verts.Length; i++)
                        {
                            Vector3 v = verts[i];
                            if (v.z < legZoneMaxZ && v.y < measuredMinY)
                                measuredMinY = v.y;
                        }
                    }
                    if (measuredMinY >= float.MaxValue * 0.5f) break;
                    legMinY = measuredMinY;
                    float errY = heelTargetFloorY - measuredMinY;
                    if (Mathf.Abs(errY) < 0.0015f) break;
                    ankleY = Mathf.Clamp(ankleY + errY, 0.030f, 0.560f);
                }
            }
            finally
            {
                if (reusableBakeMesh == null) UnityEngine.Object.DestroyImmediate(tmp);
            }
        }

        /// <summary>
        /// Poses the supine partner with a gravity-grounded, non-arched back (ZERO backward hyperextension):
        ///   - Compensates the partner's native standing S-curve (forward neck tilt & lumbar lordosis) so
        ///     UpperChest/Neck and Chest lie genuinely flat on the floor (y = 0.000m)
        ///   - Gently flexes the lower spine/pelvis forward (concave-up, dropping straight from Milltina's
        ///     thighs onto the floor — eliminating the mid-air floating waist gap!)
        ///   - Pairs with extended / soft-knee legs whose foot soles are NOT planted flat on the floor.
        /// </summary>
        /// <summary>
        /// Poses the partner with exact world-space spine segment pitches (cancelling native standing S-curve &amp; forward head dive)
        /// so the relaxed upper back lies completely flush on the floor (y = 0.000m) and the lumbar/pelvis drapes naturally under
        /// gravity onto Milltina's seated thighs &amp; knees.
        /// </summary>
        public void ApplyGravityDrapedExtendedLegsPose(
            GravitySpineAngles angles,
            float legSpreadDeg,
            float worldShiftZ,
            float kneeFlexDeg,
            float heelTargetFloorY,
            out float upperBackMinY,
            out float legMinY,
            Mesh reusableBakeMesh = null,
            bool groundLegsAndArms = true,
            float kneeRollDeg = 12f)
        {
            if (!IsInitialized) throw new InvalidOperationException("SupinePartnerForearmBridgeSolver is not initialized.");

            _hips.rotation  = Quaternion.AngleAxis(angles.HipsDeg       - _nativeHipsPitchDeg,       Vector3.right) * _baseHipsRot;
            _spine.rotation = Quaternion.AngleAxis(angles.SpineDeg      - _nativeSpinePitchDeg,      Vector3.right) * _baseSpineRot;
            _chest.rotation = Quaternion.AngleAxis(angles.ChestDeg      - _nativeChestPitchDeg,      Vector3.right) * _baseChestRot;
            if (_upperChest != null)
                _upperChest.rotation = Quaternion.AngleAxis(angles.UpperChestDeg - _nativeUpperChestPitchDeg, Vector3.right) * _baseUpperChestRot;
            if (_neck != null)
                _neck.rotation = Quaternion.AngleAxis(angles.UpperChestDeg - _nativeNeckPitchDeg, Vector3.right) * _baseNeckRot;

            if (_pLUpperArm != null) _pLUpperArm.rotation = _baseLUpperArmRot;
            if (_pRUpperArm != null) _pRUpperArm.rotation = _baseRUpperArmRot;

            // Anchor Hips X/Z at CalibratedBaseHipsPos + worldShiftZ so varying spine angles NEVER drifts WaistGapZ
            // and steeper lumbar/thoracic drape pulls Chest & UpperChest closer to Milltina's knees and straight onto the floor.
            _hips.position = new Vector3(CalibratedBaseHipsPos.x, _hips.position.y, CalibratedBaseHipsPos.z + worldShiftZ);

            float spreadRad = Mathf.Clamp(legSpreadDeg, 4f, 65f) * Mathf.Deg2Rad;
            float flexRad = Mathf.Clamp(kneeFlexDeg, 1f, 130f) * Mathf.Deg2Rad;

            void PoseBothLegs(float ankleY)
            {
                PoseSingleExtendedLeg(
                    _negXUpperLeg, _negXKnee, _negXFoot,
                    _baseNegXUpperLegRot, _baseNegXKneeRot, _baseNegXFootLocalRot,
                    _negXThighDirBase, _negXShinDirBase, _negXLegFwdBase,
                    sideSign: -1f, spreadRad: spreadRad, flexRad: flexRad, targetAnkleY: ankleY, kneeRollDeg: kneeRollDeg);

                PoseSingleExtendedLeg(
                    _posXUpperLeg, _posXKnee, _posXFoot,
                    _basePosXUpperLegRot, _basePosXKneeRot, _basePosXFootLocalRot,
                    _posXThighDirBase, _posXShinDirBase, _posXLegFwdBase,
                    sideSign: +1f, spreadRad: spreadRad, flexRad: flexRad, targetAnkleY: ankleY, kneeRollDeg: kneeRollDeg);
            }

            Mesh tmp = reusableBakeMesh ?? new Mesh();
            upperBackMinY = 0f;
            legMinY = 0f;
            try
            {
                // 1) Ground strictly the torso/back skin flush to floor y = 0.000m (arms/legs cannot prop up the back)
                float initAnkleY = Mathf.Clamp(heelTargetFloorY + 0.066f, 0.045f, 0.520f);
                PoseBothLegs(initAnkleY);

                float measuredBackMinY = float.MaxValue;
                float torsoMinZ = _hips.position.z - 0.06f;
                for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                {
                    var s = PartnerRenderers[ri];
                    if (s == null || !s.enabled || s.sharedMesh == null) continue;
                    var verts = BakeWorldVerts(s, tmp);
                    var bIdxs = (_backAndButtVertIndicesPerRenderer != null && ri < _backAndButtVertIndicesPerRenderer.Length)
                        ? _backAndButtVertIndicesPerRenderer[ri] : null;
                    int count = (bIdxs != null && bIdxs.Length > 0) ? bIdxs.Length : verts.Length;
                    for (int k = 0; k < count; k++)
                    {
                        Vector3 v = verts[(bIdxs != null && bIdxs.Length > 0) ? bIdxs[k] : k];
                        if (v.z >= torsoMinZ && v.y < measuredBackMinY)
                            measuredBackMinY = v.y;
                    }
                }
                if (measuredBackMinY < float.MaxValue * 0.5f)
                {
                    _hips.position += new Vector3(0f, -measuredBackMinY, 0f);
                    upperBackMinY = 0f;
                }

                if (!groundLegsAndArms)
                    return;

                // 2) Keep relaxed arms resting cleanly on the floor (y >= 0.001m) if UpperChest lowered them slightly below floor
                void KeepArmAboveFloor(Transform upperArm, Quaternion baseRot, bool isNegXSide)
                {
                    if (upperArm == null) return;
                    for (int pass = 0; pass < 3; pass++)
                    {
                        float armMinY = float.MaxValue;
                        for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                        {
                            var s = PartnerRenderers[ri];
                            if (s == null || !s.enabled || s.sharedMesh == null) continue;
                            var verts = BakeWorldVerts(s, tmp);
                            var aIdxs = (_armVertIndicesPerRenderer != null && ri < _armVertIndicesPerRenderer.Length)
                                ? _armVertIndicesPerRenderer[ri] : null;
                            if (aIdxs == null || aIdxs.Length == 0) continue;
                            for (int k = 0; k < aIdxs.Length; k++)
                            {
                                Vector3 v = verts[aIdxs[k]];
                                bool matchesSide = isNegXSide ? (v.x < _hips.position.x - 0.05f) : (v.x > _hips.position.x + 0.05f);
                                if (matchesSide && v.y < armMinY) armMinY = v.y;
                            }
                        }
                        if (armMinY >= 0.001f || armMinY >= float.MaxValue * 0.5f) break;
                        float liftDeg = Mathf.Clamp((0.003f - armMinY) * 180f, 1.5f, 18f);
                        // Rotate upperArm slightly upward (+Y) around horizontal axis perpendicular to the arm
                        Vector3 armAxis = upperArm.position - _upperBackAnchor.position;
                        armAxis.y = 0f;
                        Vector3 rotAxis = armAxis.sqrMagnitude > 1e-4f
                            ? Vector3.Cross(Vector3.up, armAxis.normalized).normalized
                            : (isNegXSide ? Vector3.forward : Vector3.back);
                        Quaternion qPlus = Quaternion.AngleAxis(liftDeg, rotAxis) * upperArm.rotation;
                        Quaternion qMinus = Quaternion.AngleAxis(-liftDeg, rotAxis) * upperArm.rotation;
                        upperArm.rotation = qPlus;
                        float yPlus = upperArm.childCount > 0 ? upperArm.GetChild(0).position.y : upperArm.position.y;
                        upperArm.rotation = qMinus;
                        float yMinus = upperArm.childCount > 0 ? upperArm.GetChild(0).position.y : upperArm.position.y;
                        upperArm.rotation = yPlus >= yMinus ? qPlus : qMinus;
                    }
                }
                if (_pLUpperArm != null) KeepArmAboveFloor(_pLUpperArm, _baseLUpperArmRot, _pLUpperArm.position.x < _hips.position.x);
                if (_pRUpperArm != null) KeepArmAboveFloor(_pRUpperArm, _baseRUpperArmRot, _pRUpperArm.position.x < _hips.position.x);

                // 3) Ground heels/calves cleanly to heelTargetFloorY (soles NOT planted flat on floor)
                float ankleY = initAnkleY;
                for (int pass = 0; pass < 3; pass++)
                {
                    PoseBothLegs(ankleY);
                    float measuredMinY = float.MaxValue;
                    float legZoneMaxZ = _hips.position.z - 0.12f;
                    foreach (var s in PartnerRenderers)
                    {
                        if (s == null || !s.enabled || s.sharedMesh == null) continue;
                        var verts = BakeWorldVerts(s, tmp);
                        for (int i = 0; i < verts.Length; i++)
                        {
                            Vector3 v = verts[i];
                            if (v.z < legZoneMaxZ && v.y < measuredMinY)
                                measuredMinY = v.y;
                        }
                    }
                    if (measuredMinY >= float.MaxValue * 0.5f) break;
                    legMinY = measuredMinY;
                    float errY = heelTargetFloorY - measuredMinY;
                    if (Mathf.Abs(errY) < 0.0015f) break;
                    ankleY = Mathf.Clamp(ankleY + errY, 0.030f, 0.560f);
                }

                // Re-verify upper-back floor contact after leg pose
                float finalBackMinY = float.MaxValue;
                float finalTorsoMinZ = _hips.position.z + 0.04f;
                for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                {
                    var s = PartnerRenderers[ri];
                    if (s == null || !s.enabled || s.sharedMesh == null) continue;
                    var verts = BakeWorldVerts(s, tmp);
                    var bIdxs = (_backAndButtVertIndicesPerRenderer != null && ri < _backAndButtVertIndicesPerRenderer.Length)
                        ? _backAndButtVertIndicesPerRenderer[ri] : null;
                    int count = (bIdxs != null && bIdxs.Length > 0) ? bIdxs.Length : verts.Length;
                    for (int k = 0; k < count; k++)
                    {
                        Vector3 v = verts[(bIdxs != null && bIdxs.Length > 0) ? bIdxs[k] : k];
                        if (v.z >= finalTorsoMinZ && v.y < finalBackMinY)
                            finalBackMinY = v.y;
                    }
                }
                if (finalBackMinY < float.MaxValue * 0.5f)
                    upperBackMinY = finalBackMinY;
            }
            finally
            {
                if (reusableBakeMesh == null) UnityEngine.Object.DestroyImmediate(tmp);
            }
        }

        public void ApplyFlatBackExtendedLegsPose(
            float torsoPitchDeg,
            float legSpreadDeg,
            float worldShiftZ,
            float kneeFlexDeg,
            float heelTargetFloorY,
            out float upperBackMinY,
            out float legMinY,
            Mesh reusableBakeMesh = null)
        {
            float lift = Mathf.Clamp(torsoPitchDeg, 0f, 60f);
            var angles = new GravitySpineAngles
            {
                HipsDeg = Mathf.Clamp(lift * 0.85f, 0f, 62f),
                SpineDeg = Mathf.Clamp(lift * 0.95f, 0f, 64f),
                ChestDeg = Mathf.Clamp(lift * 0.32f, 0f, 36f),
                UpperChestDeg = 0f
            };
            ApplyGravityDrapedExtendedLegsPose(angles, legSpreadDeg, worldShiftZ, kneeFlexDeg, heelTargetFloorY, out upperBackMinY, out legMinY, reusableBakeMesh, true);
        }

        /// <summary>
        /// Physics-based gravity drape solver for a completely relaxed supine upper body resting on Milltina's seated thighs/knees
        /// AND the floor simultaneously. Optimizes exact world pitches (Hips, Spine, Chest, UpperChest) to minimize floating air gap
        /// along the entire back/buttocks subject to zero penetration (true 3D signed surface clearance against Milltina's thighs/knees/shins,
        /// zero dilated force-field bubble) and zero backward arch (no hyper-extension).
        /// </summary>
        public GravitySpineAngles SolveGravityDrapedSpineToThighsAndFloor(
            Vector3[] milltinaThighVerts,
            Vector3[] milltinaThighNormals,
            float legSpreadDeg,
            float worldShiftZ,
            float kneeFlexDeg,
            float heelTargetFloorY,
            out float upperBackMinY,
            out float minThighClearM,
            out int thighPenVerts,
            out float meanBackAirGapM,
            out float maxBackAirGapM,
            out float legMinY,
            Mesh reusableBakeMesh = null,
            GravitySpineAngles? warmStart = null,
            bool fastRefine = false,
            float maxPelvisMeshTiltDeg = 999f,
            float kneeRollDeg = 12f,
            float maxSpinePitchDeg = 999f)
        {
            Mesh tmp = reusableBakeMesh ?? new Mesh();
            upperBackMinY = 0f;
            minThighClearM = 0f;
            thighPenVerts = 0;
            meanBackAirGapM = 0f;
            maxBackAirGapM = 0f;
            legMinY = 0f;

            try
            {
                // Build fast 2D XZ spatial buckets of Milltina's thigh/knee/shin vertices + outward normals
                const float cellSize = 0.025f;
                const float tightCell = 0.014f;
                var grid = new System.Collections.Generic.Dictionary<long, System.Collections.Generic.List<int>>(256);
                var topYGrid = new System.Collections.Generic.Dictionary<long, float>(256);
                var botYGrid = new System.Collections.Generic.Dictionary<long, float>(256);
                long PackCell(int gx, int gz) => ((long)(gx + 4096) << 16) | (uint)(gz + 4096);

                int mCount = milltinaThighVerts != null ? milltinaThighVerts.Length : 0;
                bool hasNormals = milltinaThighNormals != null && milltinaThighNormals.Length == mCount;
                for (int i = 0; i < mCount; i++)
                {
                    Vector3 tv = milltinaThighVerts[i];
                    long k = PackCell(Mathf.FloorToInt(tv.x / cellSize), Mathf.FloorToInt(tv.z / cellSize));
                    if (!grid.TryGetValue(k, out var list))
                    {
                        list = new System.Collections.Generic.List<int>(16);
                        grid[k] = list;
                    }
                    list.Add(i);

                    long tk = PackCell(Mathf.RoundToInt(tv.x / tightCell), Mathf.RoundToInt(tv.z / tightCell));
                    if (!topYGrid.TryGetValue(tk, out float prevTop) || tv.y > prevTop) topYGrid[tk] = tv.y;
                    if (!botYGrid.TryGetValue(tk, out float prevBot) || tv.y < prevBot) botYGrid[tk] = tv.y;
                }

                // Clamp angles cleanly onto natural relaxed human spine limits (zero backward arch / no broken kinks).
                // Note: native standing rest pose already has (_nativeSpinePitchDeg - _nativeHipsPitchDeg) ~ +10 deg,
                // so SpineDeg - HipsDeg <= +26 deg is only <= +16 deg actual local lumbar bend while keeping the pelvis
                // flat & low along Milltina's sloping thighs (prevents tailbone stab & hip-socket lift into Milltina's hands!).
                float nativeLumbarDelta = _nativeSpinePitchDeg - _nativeHipsPitchDeg;
                bool lockHorizontalPelvis = maxPelvisMeshTiltDeg < 100f;
                float clampedHipsWorldMax = _nativeHipsPitchDeg + maxPelvisMeshTiltDeg;
                float clampedHipsWorldMin = Mathf.Max(_nativeHipsPitchDeg - 20.0f, Mathf.Min(_nativeHipsPitchDeg - 4.0f, clampedHipsWorldMax - 4.0f));
                GravitySpineAngles ClampAngles(GravitySpineAngles a)
                {
                    if (lockHorizontalPelvis)
                    {
                        // Keep partner pelvis/waist mesh within [clampedHipsWorldMin, clampedHipsWorldMax]
                        // while allowing Spine -> Chest -> UpperChest to drape smoothly down onto the floor under gravity.
                        float spineCap = maxSpinePitchDeg < 100f ? Mathf.Clamp(maxSpinePitchDeg, 0f, 68f) : 68f;
                        float chestCap = maxSpinePitchDeg < 100f ? Mathf.Clamp(maxSpinePitchDeg, 0f, 58f) : 58f;
                        a.HipsDeg = Mathf.Clamp(a.HipsDeg, clampedHipsWorldMin, clampedHipsWorldMax);
                        a.UpperChestDeg = Mathf.Clamp(a.UpperChestDeg, 0.0f, 12.0f);
                        a.ChestDeg = Mathf.Clamp(a.ChestDeg, Mathf.Max(0f, a.UpperChestDeg - 2f), Mathf.Min(chestCap, a.UpperChestDeg + 50f));
                        a.SpineDeg = Mathf.Clamp(a.SpineDeg, Mathf.Max(0f, a.ChestDeg - 12f), Mathf.Min(spineCap, a.ChestDeg + 42f));
                        return a;
                    }
                    a.UpperChestDeg = Mathf.Clamp(a.UpperChestDeg, 1.0f, 7.5f);
                    a.ChestDeg = Mathf.Clamp(a.ChestDeg, Mathf.Max(0f, a.UpperChestDeg - 2f), Mathf.Min(32f, a.UpperChestDeg + 32f));
                    a.SpineDeg = Mathf.Clamp(a.SpineDeg, Mathf.Max(0f, a.ChestDeg - 6f), Mathf.Min(64f, a.ChestDeg + 46f));
                    a.HipsDeg = Mathf.Clamp(a.HipsDeg, Mathf.Max(18f, a.SpineDeg - 26f), Mathf.Min(42f, a.SpineDeg + 12f));
                    return a;
                }

                const int numBins = 16;
                float[] binMinAirGap = new float[numBins];
                bool[] binHasVert = new bool[numBins];

                float EvaluateCandidate(
                    GravitySpineAngles cand,
                    int vertStride,
                    bool groundFull,
                    out float outMinClearM,
                    out int outPenVerts,
                    out float outMeanAirM,
                    out float outMaxAirM,
                    out float outBackMinY,
                    out float outLegMinY)
                {
                    ApplyGravityDrapedExtendedLegsPose(cand, legSpreadDeg, worldShiftZ, kneeFlexDeg, heelTargetFloorY,
                        out outBackMinY, out outLegMinY, tmp, groundFull, kneeRollDeg);

                    float hipsZ = _hips.position.z;
                    float hipsX = _hips.position.x;
                    float hipsY = _hips.position.y;
                    float neckZ = _neck != null ? _neck.position.z : (_upperBackAnchor != null ? _upperBackAnchor.position.z : hipsZ + 0.42f);
                    float chestZ = _chest != null ? _chest.position.z : hipsZ + 0.16f;
                    float zLo = hipsZ - 0.09f;
                    float zHi = Mathf.Max(zLo + 0.25f, neckZ);
                    float zSpan = zHi - zLo;

                    for (int b = 0; b < numBins; b++) { binMinAirGap[b] = float.MaxValue; binHasVert[b] = false; }

                    outMinClearM = float.MaxValue;
                    outPenVerts = 0;
                    float penDepthSum = 0f;

                    for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                    {
                        var s = PartnerRenderers[ri];
                        if (s == null || !s.enabled || s.sharedMesh == null) continue;
                        var verts = BakeWorldVerts(s, tmp);
                        var bIdxs = (_backAndButtVertIndicesPerRenderer != null && ri < _backAndButtVertIndicesPerRenderer.Length)
                            ? _backAndButtVertIndicesPerRenderer[ri] : null;
                        int count = (bIdxs != null && bIdxs.Length > 0) ? bIdxs.Length : verts.Length;

                        for (int k = 0; k < count; k += vertStride)
                        {
                            Vector3 bv = verts[(bIdxs != null && bIdxs.Length > 0) ? bIdxs[k] : k];
                            if (bv.z < hipsZ - 0.14f || bv.z > neckZ + 0.04f) continue;
                            if (Mathf.Abs(bv.x - hipsX) > 0.20f) continue;
                            if (bv.y > hipsY + 0.02f) continue;

                            float signedClear = float.MaxValue;

                            if (mCount > 0)
                            {
                                int cgx = Mathf.FloorToInt(bv.x / cellSize);
                                int cgz = Mathf.FloorToInt(bv.z / cellSize);
                                float bestSq = 0.065f * 0.065f;
                                int bestIdx = -1;
                                for (int ox = -1; ox <= 1; ox++)
                                {
                                    for (int oz = -1; oz <= 1; oz++)
                                    {
                                        if (!grid.TryGetValue(PackCell(cgx + ox, cgz + oz), out var list)) continue;
                                        for (int li = 0; li < list.Count; li++)
                                        {
                                            int ti = list[li];
                                            Vector3 tv = milltinaThighVerts[ti];
                                            float dx = bv.x - tv.x;
                                            float dy = bv.y - tv.y;
                                            float dz = bv.z - tv.z;
                                            float sq = dx * dx + dy * dy + dz * dz;
                                            if (sq < bestSq)
                                            {
                                                bestSq = sq;
                                                bestIdx = ti;
                                            }
                                        }
                                    }
                                }

                                if (bestIdx >= 0)
                                {
                                    float d3 = Mathf.Sqrt(bestSq);
                                    if (hasNormals)
                                    {
                                        float sDot = Vector3.Dot(bv - milltinaThighVerts[bestIdx], milltinaThighNormals[bestIdx]);
                                        signedClear = sDot < 0f ? sDot : d3;
                                    }
                                    else
                                    {
                                        signedClear = bv.y - milltinaThighVerts[bestIdx].y;
                                    }
                                }

                                // Monotonic vertical guard:
                                //   - Over horizontal thigh top (z <= hipsZ + 0.03m): tight -4mm guard keeps buttocks flush on thighs (never -9mm)
                                //   - Over sloping knee/shin cliff (z > hipsZ + 0.03m): only deep pass-through (-14mm); surface relies on exact 3D outward normal
                                long tk = PackCell(Mathf.RoundToInt(bv.x / tightCell), Mathf.RoundToInt(bv.z / tightCell));
                                float directSupportY = 0f;
                                if (topYGrid.TryGetValue(tk, out float topY) && botYGrid.TryGetValue(tk, out float botY))
                                {
                                    directSupportY = Mathf.Max(0f, topY);
                                    float vGuardThresh = (bv.z <= hipsZ + 0.03f) ? 0.004f : 0.014f;
                                    if (bv.y < topY - vGuardThresh && bv.y > botY - 0.010f)
                                    {
                                        float vPen = bv.y - topY;
                                        if (vPen < signedClear) signedClear = vPen;
                                    }
                                }

                                if (signedClear < outMinClearM) outMinClearM = signedClear;
                                // Allow tiny -0.8mm soft skin contact without penalty; steeply penalize anything deeper
                                if (signedClear < -0.0008f)
                                {
                                    float depth = -0.0008f - signedClear;
                                    penDepthSum += depth;
                                    if (signedClear < -0.0018f) outPenVerts++;
                                }

                                // True vertical gravity air-gap directly above support (Milltina thigh/knee directly underneath, or floor y=0 past knees!)
                                if (Mathf.Abs(bv.x - hipsX) <= 0.145f && bv.z >= zLo && bv.z <= zHi)
                                {
                                    float supportGap = Mathf.Max(0f, bv.y - directSupportY);
                                    int bin = Mathf.Clamp((int)(((bv.z - zLo) / zSpan) * numBins), 0, numBins - 1);
                                    binHasVert[bin] = true;
                                    if (supportGap < binMinAirGap[bin]) binMinAirGap[bin] = supportGap;
                                }
                            }
                            else if (Mathf.Abs(bv.x - hipsX) <= 0.145f && bv.z >= zLo && bv.z <= zHi)
                            {
                                float supportGap = Mathf.Max(0f, bv.y);
                                int bin = Mathf.Clamp((int)(((bv.z - zLo) / zSpan) * numBins), 0, numBins - 1);
                                binHasVert[bin] = true;
                                if (supportGap < binMinAirGap[bin]) binMinAirGap[bin] = supportGap;
                            }
                        }
                    }

                    if (outMinClearM >= float.MaxValue * 0.5f) outMinClearM = 0.05f;

                    float airSum = 0f;
                    float airWeightedCost = 0f;
                    float airMax = 0f;
                    int validBins = 0;
                    for (int b = 0; b < numBins; b++)
                    {
                        if (!binHasVert[b]) continue;
                        float g = binMinAirGap[b];
                        airSum += g;
                        if (g > airMax) airMax = g;
                        // Extra gravity weight on lower/mid back & waist zone where floating is most noticeable
                        float bz = zLo + ((b + 0.5f) / numBins) * zSpan;
                        float wZone = (bz >= hipsZ - 0.05f && bz <= chestZ + 0.14f) ? 1.65f : 1.0f;
                        airWeightedCost += wZone * (g + 8.0f * g * g);
                        validBins++;
                    }
                    outMeanAirM = validBins > 0 ? (airSum / validBins) : 0f;
                    outMaxAirM = airMax;
                    float gravCost = validBins > 0 ? (airWeightedCost / validBins) : 0f;

                    // Hard non-penetration barrier against Milltina's thighs/knees/shins
                    float worstPen = Mathf.Max(0f, -0.0005f - outMinClearM);
                    float penCost = 55.0f * worstPen + 3500.0f * worstPen * worstPen + 0.12f * penDepthSum * vertStride + 0.006f * outPenVerts * vertStride;

                    // Gentle anatomical smoothness tie-breaker + real pelvic gravity mass (keeps pelvis settled low on thighs)
                    float localLumbar = (cand.SpineDeg - cand.HipsDeg) - nativeLumbarDelta;
                    float bend2 = cand.ChestDeg - cand.SpineDeg;
                    float bend3 = cand.UpperChestDeg - cand.ChestDeg;
                    float archPenalty = (!lockHorizontalPelvis && localLumbar > 12f) ? 0.000018f * (localLumbar - 12f) * (localLumbar - 12f) : 0f;
                    // When pelvis is locked horizontal, distribute thoracic/lumbar curve evenly across Spine & Chest so no single joint kinks
                    float smoothCost = lockHorizontalPelvis
                        ? 0.000004f * (bend2 * bend2 + bend3 * bend3 + 0.35f * localLumbar * localLumbar)
                        : 0.0000025f * (localLumbar * localLumbar + bend2 * bend2 + bend3 * bend3) + archPenalty;
                    float pelvisGravCost = 0.24f * Mathf.Max(0f, hipsY - 0.18f);

                    return gravCost + pelvisGravCost + penCost + smoothCost;
                }

                GravitySpineAngles best;
                float bestCost = float.MaxValue;
                int searchStride = 2;

                if (warmStart.HasValue)
                {
                    best = ClampAngles(warmStart.Value);
                    bestCost = EvaluateCandidate(best, searchStride, false, out _, out _, out _, out _, out _, out _);
                }
                else
                {
                    var seeds = lockHorizontalPelvis
                        ? new GravitySpineAngles[]
                        {
                            new GravitySpineAngles { HipsDeg = _nativeHipsPitchDeg, SpineDeg = 0f,  ChestDeg = 0f,  UpperChestDeg = 0f },
                            new GravitySpineAngles { HipsDeg = _nativeHipsPitchDeg, SpineDeg = 8f,  ChestDeg = 6f,  UpperChestDeg = 1f },
                            new GravitySpineAngles { HipsDeg = clampedHipsWorldMax, SpineDeg = 12f, ChestDeg = 8f,  UpperChestDeg = 2f },
                            new GravitySpineAngles { HipsDeg = clampedHipsWorldMax, SpineDeg = 22f, ChestDeg = 16f, UpperChestDeg = 3f },
                            new GravitySpineAngles { HipsDeg = clampedHipsWorldMax, SpineDeg = 32f, ChestDeg = 24f, UpperChestDeg = 3f },
                            new GravitySpineAngles { HipsDeg = clampedHipsWorldMax, SpineDeg = 35f, ChestDeg = 35f, UpperChestDeg = 4f },
                            new GravitySpineAngles { HipsDeg = clampedHipsWorldMax, SpineDeg = 48f, ChestDeg = 42f, UpperChestDeg = 5f },
                            new GravitySpineAngles { HipsDeg = clampedHipsWorldMax, SpineDeg = 56f, ChestDeg = 48f, UpperChestDeg = 6f },
                            new GravitySpineAngles { HipsDeg = clampedHipsWorldMax, SpineDeg = 62f, ChestDeg = 36f, UpperChestDeg = 4f },
                            new GravitySpineAngles { HipsDeg = clampedHipsWorldMax, SpineDeg = 52f, ChestDeg = 28f, UpperChestDeg = 4f },
                            new GravitySpineAngles { HipsDeg = clampedHipsWorldMax, SpineDeg = 64f, ChestDeg = 52f, UpperChestDeg = 8f },
                        }
                        : new GravitySpineAngles[]
                        {
                            new GravitySpineAngles { HipsDeg = 22f, SpineDeg = 38f, ChestDeg = 6f,  UpperChestDeg = 3f },
                            new GravitySpineAngles { HipsDeg = 28f, SpineDeg = 44f, ChestDeg = 8f,  UpperChestDeg = 3f },
                            new GravitySpineAngles { HipsDeg = 28f, SpineDeg = 48f, ChestDeg = 10f, UpperChestDeg = 4f },
                            new GravitySpineAngles { HipsDeg = 34f, SpineDeg = 56f, ChestDeg = 12f, UpperChestDeg = 4f },
                            new GravitySpineAngles { HipsDeg = 38f, SpineDeg = 60f, ChestDeg = 14f, UpperChestDeg = 5f },
                            new GravitySpineAngles { HipsDeg = 32f, SpineDeg = 52f, ChestDeg = 8f,  UpperChestDeg = 5f },
                            new GravitySpineAngles { HipsDeg = 40f, SpineDeg = 54f, ChestDeg = 16f, UpperChestDeg = 4f },
                        };
                    best = ClampAngles(seeds[0]);
                    for (int si = 0; si < seeds.Length; si++)
                    {
                        var sc = ClampAngles(seeds[si]);
                        float c = EvaluateCandidate(sc, searchStride, false, out _, out _, out _, out _, out _, out _);
                        if (c < bestCost) { bestCost = c; best = sc; }
                    }
                }

                float[] steps = fastRefine ? new[] { 3.0f, 1.0f } : new[] { 8.0f, 4.0f, 2.0f, 1.0f };
                for (int si = 0; si < steps.Length; si++)
                {
                    float st = steps[si];
                    int curStride = (!fastRefine && si == steps.Length - 1) ? 1 : searchStride;
                    if (curStride != searchStride)
                        bestCost = EvaluateCandidate(best, curStride, false, out _, out _, out _, out _, out _, out _);
                    bool improved = true;
                    int guard = 0;
                    while (improved && guard++ < 4)
                    {
                        improved = false;
                        // Single-axis and height-preserving coupled neighbor moves (breaks valleys where Chest drops while Hips/Spine steepen!)
                        var moves = new GravitySpineAngles[]
                        {
                            new GravitySpineAngles { HipsDeg = best.HipsDeg + st, SpineDeg = best.SpineDeg,      ChestDeg = best.ChestDeg,      UpperChestDeg = best.UpperChestDeg },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg - st, SpineDeg = best.SpineDeg,      ChestDeg = best.ChestDeg,      UpperChestDeg = best.UpperChestDeg },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg,      SpineDeg = best.SpineDeg + st, ChestDeg = best.ChestDeg,      UpperChestDeg = best.UpperChestDeg },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg,      SpineDeg = best.SpineDeg - st, ChestDeg = best.ChestDeg,      UpperChestDeg = best.UpperChestDeg },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg,      SpineDeg = best.SpineDeg,      ChestDeg = best.ChestDeg + st, UpperChestDeg = best.UpperChestDeg },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg,      SpineDeg = best.SpineDeg,      ChestDeg = best.ChestDeg - st, UpperChestDeg = best.UpperChestDeg },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg,      SpineDeg = best.SpineDeg,      ChestDeg = best.ChestDeg,      UpperChestDeg = best.UpperChestDeg + st * 0.5f },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg,      SpineDeg = best.SpineDeg,      ChestDeg = best.ChestDeg,      UpperChestDeg = best.UpperChestDeg - st * 0.5f },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg + st, SpineDeg = best.SpineDeg + st, ChestDeg = best.ChestDeg,      UpperChestDeg = best.UpperChestDeg },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg - st, SpineDeg = best.SpineDeg - st, ChestDeg = best.ChestDeg,      UpperChestDeg = best.UpperChestDeg },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg,      SpineDeg = best.SpineDeg + st, ChestDeg = best.ChestDeg - st, UpperChestDeg = best.UpperChestDeg },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg,      SpineDeg = best.SpineDeg - st, ChestDeg = best.ChestDeg + st, UpperChestDeg = best.UpperChestDeg },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg + st, SpineDeg = best.SpineDeg + st, ChestDeg = best.ChestDeg - st, UpperChestDeg = best.UpperChestDeg },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg - st, SpineDeg = best.SpineDeg - st, ChestDeg = best.ChestDeg + st, UpperChestDeg = best.UpperChestDeg },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg + st, SpineDeg = best.SpineDeg + st, ChestDeg = best.ChestDeg - st, UpperChestDeg = best.UpperChestDeg + st * 0.5f },
                            new GravitySpineAngles { HipsDeg = best.HipsDeg - st, SpineDeg = best.SpineDeg - st, ChestDeg = best.ChestDeg + st, UpperChestDeg = best.UpperChestDeg - st * 0.5f },
                        };
                        for (int mi = 0; mi < moves.Length; mi++)
                        {
                            var cand = ClampAngles(moves[mi]);
                            if (Mathf.Abs(cand.HipsDeg - best.HipsDeg) < 1e-3f &&
                                Mathf.Abs(cand.SpineDeg - best.SpineDeg) < 1e-3f &&
                                Mathf.Abs(cand.ChestDeg - best.ChestDeg) < 1e-3f &&
                                Mathf.Abs(cand.UpperChestDeg - best.UpperChestDeg) < 1e-3f)
                                continue;
                            float c = EvaluateCandidate(cand, curStride, false, out _, out _, out _, out _, out _, out _);
                            if (c + 1e-6f < bestCost)
                            {
                                bestCost = c;
                                best = cand;
                                improved = true;
                            }
                        }
                    }
                }

                // Final full-resolution evaluation & full leg+arm floor grounding
                EvaluateCandidate(best, 1, true,
                    out minThighClearM, out thighPenVerts, out meanBackAirGapM, out maxBackAirGapM,
                    out upperBackMinY, out legMinY);
                return best;
            }
            finally
            {
                if (reusableBakeMesh == null) UnityEngine.Object.DestroyImmediate(tmp);
            }
        }

        /// <summary>
        /// Legacy single-scalar wrapper retained for backward compatibility.
        /// </summary>
        public float SolveFlatBackPitchToThighsAndFloor(
            Vector3[] milltinaThighSurfaceVerts,
            float legSpreadDeg,
            float worldShiftZ,
            float kneeFlexDeg,
            float heelTargetFloorY,
            float targetThighGapM,
            out float upperBackMinY,
            out float backToThighGapM,
            out float legMinY,
            Mesh reusableBakeMesh = null)
        {
            var solved = SolveGravityDrapedSpineToThighsAndFloor(
                milltinaThighSurfaceVerts, null, legSpreadDeg, worldShiftZ, kneeFlexDeg, heelTargetFloorY,
                out upperBackMinY, out backToThighGapM, out _, out _, out _, out legMinY, reusableBakeMesh);
            return solved.SpineDeg;
        }

        private static void PoseSingleExtendedLeg(
            Transform upperLeg,
            Transform knee,
            Transform foot,
            Quaternion baseUpperRot,
            Quaternion baseKneeRot,
            Quaternion baseFootLocalRot,
            Vector3 baseThighDir,
            Vector3 baseShinDir,
            Vector3 baseLegFwd,
            float sideSign,
            float spreadRad,
            float flexRad,
            float targetAnkleY,
            float kneeRollDeg = 12f)
        {
            Vector3 H = upperLeg.position;
            float l1 = Vector3.Distance(upperLeg.position, knee.position);
            float l2 = Vector3.Distance(knee.position, foot.position);
            if (l1 < 1e-4f || l2 < 1e-4f) return;

            float d = Mathf.Sqrt(Mathf.Max(1e-6f, l1 * l1 + l2 * l2 + 2f * l1 * l2 * Mathf.Cos(flexRad)));
            d = Mathf.Clamp(d, Mathf.Abs(l1 - l2) + 0.015f, (l1 + l2) * 0.997f);

            float dy = Mathf.Clamp(targetAnkleY - H.y, -d * 0.78f, d * 0.65f);
            float horizLen = Mathf.Sqrt(Mathf.Max(1e-5f, d * d - dy * dy));
            Vector3 horizDir = new Vector3(sideSign * Mathf.Sin(spreadRad), 0f, -Mathf.Cos(spreadRad));
            Vector3 F = H + horizDir * horizLen + new Vector3(0f, dy, 0f);

            Vector3 u = (F - H).normalized;
            // Relaxed supine kneecap direction: upward (+Y) with gentle external hip roll
            float rollRad = Mathf.Clamp(kneeRollDeg, 0f, 65f) * Mathf.Deg2Rad;
            Vector3 rawPole = new Vector3(sideSign * Mathf.Sin(rollRad), Mathf.Cos(rollRad), 0f);
            Vector3 v = Vector3.ProjectOnPlane(rawPole, u);
            if (v.sqrMagnitude < 1e-5f) v = Vector3.up;
            v.Normalize();

            float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
            float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
            Vector3 K = H + u * (l1 * cosA) + v * (l1 * sinA);

            Vector3 newThighDir = (K - H).normalized;
            Vector3 newShinDir  = (F - K).normalized;

            Quaternion qThighAim = Quaternion.FromToRotation(baseThighDir, newThighDir);
            Vector3 aimedFwd = Vector3.ProjectOnPlane(qThighAim * baseLegFwd, newThighDir);
            Vector3 targetThighFwd = Vector3.ProjectOnPlane(v, newThighDir);
            Quaternion qThighTwist = Quaternion.identity;
            if (aimedFwd.sqrMagnitude > 1e-5f && targetThighFwd.sqrMagnitude > 1e-5f)
            {
                float tw = Vector3.SignedAngle(aimedFwd.normalized, targetThighFwd.normalized, newThighDir);
                qThighTwist = Quaternion.AngleAxis(tw, newThighDir);
            }
            upperLeg.rotation = qThighTwist * qThighAim * baseUpperRot;

            Quaternion qShinAim = Quaternion.FromToRotation(baseShinDir, newShinDir);
            Vector3 aimedShinFwd = Vector3.ProjectOnPlane(qShinAim * baseLegFwd, newShinDir);
            Vector3 targetShinFwd = Vector3.ProjectOnPlane(v, newShinDir);
            Quaternion qShinTwist = Quaternion.identity;
            if (aimedShinFwd.sqrMagnitude > 1e-5f && targetShinFwd.sqrMagnitude > 1e-5f)
            {
                float twS = Vector3.SignedAngle(aimedShinFwd.normalized, targetShinFwd.normalized, newShinDir);
                qShinTwist = Quaternion.AngleAxis(twS, newShinDir);
            }
            knee.rotation = qShinTwist * qShinAim * baseKneeRot;

            // Keep foot in natural relaxed supine orientation (soles NOT planted flat on floor!)
            foot.localRotation = baseFootLocalRot;
        }

        /// <summary>
        /// Drives a smooth cyclic leg-grab lift stroke from the calibrated lowest resting pose (lift01=0)
        /// upward by exact liftMeters (e.g. 0.04m = +4cm at lift01=1):
        ///   - Partner's feet soles and upper back remain rigidly fixed (0.000mm drift)
        ///   - Partner's spine arch & 2-bone knee flexion adjust smoothly so the pelvis/thighs rise +liftMeters
        ///   - Milltina's elbows flex smoothly upward to follow the rising thighs while keeping palm, finger roots,
        ///     thumb, and all 4 fingers flush on the thighs.
        /// </summary>
        public FrameDiag StepLegGrabLiftPose(
            Animator milltinaAnimator,
            float lift01,
            float liftMeters,
            ThighGrabConfig grabCfg,
            out ThighGrabDiag grabDiag)
        {
            if (!IsInitialized) throw new InvalidOperationException("SupinePartnerForearmBridgeSolver is not initialized.");
            lift01 = Mathf.Clamp01(lift01);

            // Reference lowest pelvis Y at SolvedMinArchDeg
            ApplyBridgeAndLegs(SolvedMinArchDeg, ActiveConfig.KneeOutwardDeg);
            float baseHipsY = _hips.position.y;
            float targetHipsY = baseHipsY + lift01 * Mathf.Max(0f, liftMeters);

            float solvedArch = SolvedMinArchDeg;
            float kneeOutDeg = Mathf.Lerp(ActiveConfig.KneeOutwardDeg, ActiveConfig.KneeOutwardHighDeg,
                Mathf.Clamp01(lift01 * (liftMeters / 0.10f)));

            if (lift01 > 1e-4f && liftMeters > 1e-5f)
            {
                float lo = SolvedMinArchDeg;
                float hi = Mathf.Max(ActiveConfig.MaxArchDeg, SolvedMinArchDeg + 35f);
                // Ensure hi reaches targetHipsY
                ApplyBridgeAndLegs(hi, kneeOutDeg);
                if (_hips.position.y >= targetHipsY)
                {
                    for (int it = 0; it < 14; it++)
                    {
                        float mid = 0.5f * (lo + hi);
                        ApplyBridgeAndLegs(mid, kneeOutDeg);
                        if (_hips.position.y < targetHipsY) lo = mid;
                        else hi = mid;
                    }
                    solvedArch = 0.5f * (lo + hi);
                }
                else
                {
                    solvedArch = hi;
                }
            }

            ApplyBridgeAndLegs(solvedArch, kneeOutDeg);
            grabDiag = ApplyMilltinaThighGrabPose(milltinaAnimator, grabCfg);

            float negFlex = ComputeKneeFlexDeg(_negXUpperLeg.position, _negXKnee.position, _negXFoot.position);
            float posFlex = ComputeKneeFlexDeg(_posXUpperLeg.position, _posXKnee.position, _posXFoot.position);
            float negReach = Vector3.Distance(_negXUpperLeg.position, FixedNegXFootPos) / Mathf.Max(1e-4f, ThighLengthM + ShinLengthM);
            float posReach = Vector3.Distance(_posXUpperLeg.position, FixedPosXFootPos) / Mathf.Max(1e-4f, ThighLengthM + ShinLengthM);

            return new FrameDiag
            {
                ArchDeg = solvedArch,
                HipsY = _hips.position.y,
                HipsZ = _hips.position.z,
                UpperBackPosDriftMm = Vector3.Distance(_upperBackAnchor.position, FixedUpperBackPos) * 1000f,
                UpperBackRotDriftDeg = Quaternion.Angle(_upperBackAnchor.rotation, FixedUpperBackRot),
                LeftFootPosDriftMm = Vector3.Distance(_posXFoot.position, FixedPosXFootPos) * 1000f,
                RightFootPosDriftMm = Vector3.Distance(_negXFoot.position, FixedNegXFootPos) * 1000f,
                LeftKneeFlexDeg = posFlex,
                RightKneeFlexDeg = negFlex,
                LeftLegReachRatio = posReach,
                RightLegReachRatio = negReach,
                LeftKneeWorld = _posXKnee.position,
                RightKneeWorld = _negXKnee.position
            };
        }

        private void ApplyBridgeAndLegs(float archDeg, float kneeOutwardDeg)
        {
            // 1) Spine bridge with rigidly fixed UpperBack (Neck/upper-scapulae anchor locked at 0.000mm & 0.000deg):
            //    Rotating around +X by +deg swings (-Z = Hips from UpperBack) upward (+Y).
            //    SolvedPelvisTiltDeg adjusts pelvic pitch around world +X independently of spine height so
            //    crotch+3cm surface meets TargetPlugBaseWorld while the butt rests flush on Milltina's thighs.
            if (_neck != null && _upperChest != null)
            {
                _hips.rotation = Quaternion.AngleAxis(archDeg * 1.12f + SolvedPelvisTiltDeg, Vector3.right) * _baseHipsRot;
                _spine.rotation = Quaternion.AngleAxis(archDeg * 1.00f, Vector3.right) * _baseSpineRot;
                _chest.rotation = Quaternion.AngleAxis(archDeg * 0.72f, Vector3.right) * _baseChestRot;
                _upperChest.rotation = Quaternion.AngleAxis(archDeg * 0.28f, Vector3.right) * _baseUpperChestRot;
                _neck.rotation = FixedUpperBackRot;
            }
            else if (_upperChest != null)
            {
                _hips.rotation = Quaternion.AngleAxis(archDeg * 1.15f + SolvedPelvisTiltDeg, Vector3.right) * _baseHipsRot;
                _spine.rotation = Quaternion.AngleAxis(archDeg * 0.95f, Vector3.right) * _baseSpineRot;
                _chest.rotation = Quaternion.AngleAxis(archDeg * 0.62f, Vector3.right) * _baseChestRot;
                _upperChest.rotation = FixedUpperBackRot;
            }
            else
            {
                _hips.rotation = Quaternion.AngleAxis(archDeg * 1.12f + SolvedPelvisTiltDeg, Vector3.right) * _baseHipsRot;
                _spine.rotation = Quaternion.AngleAxis(archDeg * 0.72f, Vector3.right) * _baseSpineRot;
                _chest.rotation = FixedUpperBackRot;
            }

            // Keep relaxed arms resting flat on the floor regardless of slight upper-chest flexion
            if (_pLUpperArm != null) _pLUpperArm.rotation = _baseLUpperArmRot;
            if (_pRUpperArm != null) _pRUpperArm.rotation = _baseRUpperArmRot;

            // Exact anchor lock: translate Hips so _upperBackAnchor lands on FixedUpperBackPos with 0.000mm error
            Vector3 upperBackDrift = FixedUpperBackPos - _upperBackAnchor.position;
            _hips.position += upperBackDrift;

            // 2) Analytical 2-bone leg IK for both sides with outward knee pole & rigidly planted feet
            SolveTwoBoneSupineLeg(
                _negXUpperLeg, _negXKnee, _negXFoot,
                _baseNegXUpperLegRot, _baseNegXKneeRot,
                _negXThighDirBase, _negXShinDirBase, _negXLegFwdBase,
                FixedNegXFootPos, FixedNegXFootRot,
                sideSign: -1f, kneeOutwardDeg: kneeOutwardDeg);

            SolveTwoBoneSupineLeg(
                _posXUpperLeg, _posXKnee, _posXFoot,
                _basePosXUpperLegRot, _basePosXKneeRot,
                _posXThighDirBase, _posXShinDirBase, _posXLegFwdBase,
                FixedPosXFootPos, FixedPosXFootRot,
                sideSign: +1f, kneeOutwardDeg: kneeOutwardDeg);
        }

        private void SolveTwoBoneSupineLeg(
            Transform upperLeg,
            Transform knee,
            Transform foot,
            Quaternion baseUpperRot,
            Quaternion baseKneeRot,
            Vector3 baseThighDir,
            Vector3 baseShinDir,
            Vector3 baseLegFwd,
            Vector3 targetFootPos,
            Quaternion fixedFootRot,
            float sideSign,
            float kneeOutwardDeg)
        {
            Vector3 H = upperLeg.position;
            float l1 = Vector3.Distance(upperLeg.position, knee.position);
            float l2 = Vector3.Distance(knee.position, foot.position);
            if (l1 < 1e-4f || l2 < 1e-4f) return;

            Vector3 toFoot = targetFootPos - H;
            float rawDist = toFoot.magnitude;
            float minD = Mathf.Abs(l1 - l2) + 0.015f;
            float maxD = (l1 + l2) * 0.994f;
            float d = Mathf.Clamp(rawDist, minD, maxD);
            Vector3 u = rawDist > 1e-5f ? (toFoot / rawDist) : Vector3.back;

            // Outward + upward pole direction so thighs spread cleanly onto Milltina's forearms
            float outRad = kneeOutwardDeg * Mathf.Deg2Rad;
            Vector3 rawPole = new Vector3(sideSign * Mathf.Sin(outRad), Mathf.Cos(outRad), 0.05f).normalized;
            Vector3 v = Vector3.ProjectOnPlane(rawPole, u);
            if (v.sqrMagnitude < 1e-5f) v = Vector3.up;
            v.Normalize();

            float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
            float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
            Vector3 K = H + u * (l1 * cosA) + v * (l1 * sinA);
            Vector3 F = H + u * d;

            Vector3 newThighDir = (K - H).normalized;
            Vector3 newShinDir  = (F - K).normalized;

            // Align thigh bone axis & align anatomical kneecap (+Y in supine base) toward bend pole v
            Quaternion qThighAim = Quaternion.FromToRotation(baseThighDir, newThighDir);
            Vector3 aimedFwd = Vector3.ProjectOnPlane(qThighAim * baseLegFwd, newThighDir);
            Vector3 targetThighFwd = Vector3.ProjectOnPlane(v, newThighDir);
            Quaternion qThighTwist = Quaternion.identity;
            if (aimedFwd.sqrMagnitude > 1e-5f && targetThighFwd.sqrMagnitude > 1e-5f)
            {
                float tw = Vector3.SignedAngle(aimedFwd.normalized, targetThighFwd.normalized, newThighDir);
                qThighTwist = Quaternion.AngleAxis(tw, newThighDir);
            }
            upperLeg.rotation = qThighTwist * qThighAim * baseUpperRot;

            // Align shin bone axis & keep anterior shin aligned with knee bend plane
            Quaternion qShinAim = Quaternion.FromToRotation(baseShinDir, newShinDir);
            Vector3 aimedShinFwd = Vector3.ProjectOnPlane(qShinAim * baseLegFwd, newShinDir);
            Vector3 targetShinFwd = Vector3.ProjectOnPlane(v, newShinDir);
            Quaternion qShinTwist = Quaternion.identity;
            if (aimedShinFwd.sqrMagnitude > 1e-5f && targetShinFwd.sqrMagnitude > 1e-5f)
            {
                float twS = Vector3.SignedAngle(aimedShinFwd.normalized, targetShinFwd.normalized, newShinDir);
                qShinTwist = Quaternion.AngleAxis(twS, newShinDir);
            }
            knee.rotation = qShinTwist * qShinAim * baseKneeRot;

            // Lock planted foot sole strictly flat on floor
            foot.rotation = fixedFootRot;
        }

        private void EvaluateThighForearmContact(
            Vector3 hipPos, Vector3 kneePos,
            Vector3 armElbow, Vector3 armHand,
            out float verticalGapM,
            out float lateralOffsetM,
            out float forearmY,
            out float thighY)
        {
            // Find closest point in XZ plane between thigh segment (hip -> knee) and distal forearm/wrist cradle
            Vector2 a0 = new Vector2(hipPos.x, hipPos.z);
            Vector2 a1 = new Vector2(kneePos.x, kneePos.z);
            Vector2 b0 = new Vector2(armElbow.x, armElbow.z);
            Vector2 b1 = new Vector2(armHand.x, armHand.z);

            ClosestSegmentParams2D(a0, a1, b0, b1, out float tThigh, out float tArm);
            // Bias toward the configured forearm cradle region (wrist/distal forearm where stroke amplitude peaks)
            float tArmLo = Mathf.Clamp(ActiveConfig.ForearmContactT - 0.18f, 0.35f, 0.85f);
            float tArmHi = Mathf.Clamp(ActiveConfig.ForearmContactT + 0.18f, 0.65f, 0.98f);
            tArm = Mathf.Clamp(tArm, tArmLo, tArmHi);
            Vector3 pArm = Vector3.Lerp(armElbow, armHand, tArm);

            // Re-project onto thigh segment at closest point to pArm in XZ
            Vector2 dThigh = a1 - a0;
            float lenSq = dThigh.sqrMagnitude;
            tThigh = lenSq > 1e-6f
                ? Mathf.Clamp(Vector2.Dot(new Vector2(pArm.x, pArm.z) - a0, dThigh) / lenSq, 0.18f, 0.90f)
                : 0.5f;
            Vector3 pThigh = Vector3.Lerp(hipPos, kneePos, tThigh);

            // Tapered thigh underside radius along hip->knee + wrist-tapered forearm radius
            float thighTaper = Mathf.Clamp01((tThigh - 0.30f) / 0.45f);
            float effThighRad = Mathf.Lerp(MeasuredThighRadiusM, MeasuredThighDistalRadiusM, thighTaper);
            float armTaper = Mathf.Clamp01((tArm - 0.50f) / 0.50f);
            float effArmRad = MeasuredForearmRadiusM * Mathf.Lerp(1.0f, 0.76f, armTaper);
            float sumRadii = effThighRad + effArmRad + ActiveConfig.ContactClearanceMeters;

            forearmY = pArm.y;
            thighY = pThigh.y;
            verticalGapM = (pThigh.y - pArm.y) - sumRadii;
            lateralOffsetM = Vector2.Distance(new Vector2(pThigh.x, pThigh.z), new Vector2(pArm.x, pArm.z));
        }

        private static void ClosestSegmentParams2D(Vector2 p1, Vector2 q1, Vector2 p2, Vector2 q2, out float s, out float t)
        {
            Vector2 d1 = q1 - p1;
            Vector2 d2 = q2 - p2;
            Vector2 r = p1 - p2;
            float a = Vector2.Dot(d1, d1);
            float e = Vector2.Dot(d2, d2);
            float f = Vector2.Dot(d2, r);

            if (a <= 1e-6f && e <= 1e-6f) { s = 0f; t = 0f; return; }
            if (a <= 1e-6f) { s = 0f; t = Mathf.Clamp01(f / e); return; }
            float c = Vector2.Dot(d1, r);
            if (e <= 1e-6f) { t = 0f; s = Mathf.Clamp01(-c / a); return; }

            float b = Vector2.Dot(d1, d2);
            float denom = a * e - b * b;
            s = denom > 1e-6f ? Mathf.Clamp01((b * f - c * e) / denom) : 0.5f;
            t = (b * s + f) / e;
            if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
            else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
        }

        private static float ComputeKneeFlexDeg(Vector3 hip, Vector3 knee, Vector3 foot)
        {
            Vector3 vThigh = (knee - hip).normalized;
            Vector3 vShin  = (foot - knee).normalized;
            return Vector3.Angle(vThigh, vShin);
        }

        private static void PoseSupineArmRelaxed(Transform upperArm, Transform lowerArm, Transform hand, float armDownDeg)
        {
            if (upperArm == null || lowerArm == null || Mathf.Abs(armDownDeg) < 0.01f) return;
            Quaternion origRot = upperArm.rotation;
            Transform tip = hand != null ? hand : lowerArm;

            upperArm.rotation = Quaternion.AngleAxis(armDownDeg, Vector3.up) * origRot;
            float zPlus = tip.position.z;
            upperArm.rotation = Quaternion.AngleAxis(-armDownDeg, Vector3.up) * origRot;
            float zMinus = tip.position.z;

            float bestAngle = zPlus <= zMinus ? armDownDeg : -armDownDeg;
            upperArm.rotation = Quaternion.AngleAxis(bestAngle, Vector3.up) * origRot;
        }

        /// <summary>
        /// Evaluates thigh-to-forearm contact gap at SolvedMinArchDeg (lowest butt-on-thigh pose) for a given Milltina Animator pose.
        /// Negative gap means Milltina's forearm penetrates into the partner's thigh at the lowest pose.
        /// </summary>
        public float EvaluateForearmGapAtLowestButtPoseMm(Animator milltinaAnimator)
        {
            ApplyBridgeAndLegs(SolvedMinArchDeg, ActiveConfig.KneeOutwardDeg);
            Transform mLElb = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform mLHnd = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform mRElb = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform mRHnd = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightHand);
            bool leftArmIsNegX = mLElb.position.x < mRElb.position.x;
            Vector3 negA = leftArmIsNegX ? mLElb.position : mRElb.position;
            Vector3 negB = leftArmIsNegX ? mLHnd.position : mRHnd.position;
            Vector3 posA = leftArmIsNegX ? mRElb.position : mLElb.position;
            Vector3 posB = leftArmIsNegX ? mRHnd.position : mLHnd.position;
            EvaluateThighForearmContact(_negXUpperLeg.position, _negXKnee.position, negA, negB, out float gN, out _, out _, out _);
            EvaluateThighForearmContact(_posXUpperLeg.position, _posXKnee.position, posA, posB, out float gP, out _, out _, out _);
            return 0.5f * (gN + gP) * 1000f;
        }

        private float MeasureButtMidToMilltinaThighGapM(Mesh tmpBake, Vector3[] milltinaThighVerts)
        {
            if (milltinaThighVerts == null || milltinaThighVerts.Length == 0) return MeasureButtMinY(tmpBake) - 0.145f;
            float hipsZ = _hips.position.z;
            float hipsX = _hips.position.x;
            float hipsY = _hips.position.y;
            float minGap = float.MaxValue;
            const float xzRadSq = 0.018f * 0.018f;

            // Focus specifically on the central/forward underside of the buttocks (Z >= hipsZ - 0.04m) resting on mid-thigh
            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                var s = PartnerRenderers[ri];
                var verts = BakeWorldVerts(s, tmpBake);
                var pIdxs = (_pelvisVertIndicesPerRenderer != null && ri < _pelvisVertIndicesPerRenderer.Length)
                    ? _pelvisVertIndicesPerRenderer[ri] : null;
                int count = (pIdxs != null && pIdxs.Length > 0) ? pIdxs.Length : verts.Length;
                for (int k = 0; k < count; k++)
                {
                    Vector3 bv = verts[(pIdxs != null && pIdxs.Length > 0) ? pIdxs[k] : k];
                    if (bv.y > hipsY - 0.02f || bv.y < hipsY - 0.18f) continue;
                    if (bv.z < hipsZ - 0.03f || bv.z > hipsZ + 0.12f || Mathf.Abs(bv.x - hipsX) > 0.12f) continue;

                    float localThighTopY = float.NegativeInfinity;
                    for (int ti = 0; ti < milltinaThighVerts.Length; ti++)
                    {
                        Vector3 tv = milltinaThighVerts[ti];
                        float dx = bv.x - tv.x;
                        float dz = bv.z - tv.z;
                        if (dx * dx + dz * dz <= xzRadSq && tv.y > localThighTopY)
                            localThighTopY = tv.y;
                    }
                    if (localThighTopY > float.NegativeInfinity)
                    {
                        float gap = bv.y - localThighTopY;
                        if (gap < minGap) minGap = gap;
                    }
                }
            }
            return minGap < float.MaxValue ? minGap : MeasureButtToMilltinaThighMinGapM(tmpBake, milltinaThighVerts);
        }

        private float MeasureButtToMilltinaThighMinGapM(Mesh tmpBake, Vector3[] milltinaThighVerts)
        {
            return MeasureButtToMilltinaThighMinGapM(tmpBake, milltinaThighVerts, out _, out _);
        }

        private float MeasureButtToMilltinaThighMinGapM(Mesh tmpBake, Vector3[] milltinaThighVerts, out Vector3 worstButtV, out Vector3 worstThighV)
        {
            float hipsZ = _hips.position.z;
            float hipsX = _hips.position.x;
            float hipsY = _hips.position.y;
            float minGap = float.MaxValue;
            worstButtV = Vector3.zero;
            worstThighV = Vector3.zero;
            const float xzRadSq = 0.014f * 0.014f;

            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                var s = PartnerRenderers[ri];
                var verts = BakeWorldVerts(s, tmpBake);
                var pIdxs = (_pelvisVertIndicesPerRenderer != null && ri < _pelvisVertIndicesPerRenderer.Length)
                    ? _pelvisVertIndicesPerRenderer[ri] : null;
                int count = (pIdxs != null && pIdxs.Length > 0) ? pIdxs.Length : verts.Length;
                for (int k = 0; k < count; k++)
                {
                    Vector3 bv = verts[(pIdxs != null && pIdxs.Length > 0) ? pIdxs[k] : k];
                    // Underside of partner butt/pelvis only
                    if (bv.y > hipsY - 0.01f || bv.y < hipsY - 0.18f) continue;
                    if (Mathf.Abs(bv.z - hipsZ) > 0.15f || Mathf.Abs(bv.x - hipsX) > 0.16f) continue;

                    // Find highest Milltina thigh vertex directly beneath bv in XZ
                    float localThighTopY = float.NegativeInfinity;
                    Vector3 bestTv = Vector3.zero;
                    for (int ti = 0; ti < milltinaThighVerts.Length; ti++)
                    {
                        Vector3 tv = milltinaThighVerts[ti];
                        float dx = bv.x - tv.x;
                        float dz = bv.z - tv.z;
                        if (dx * dx + dz * dz <= xzRadSq && tv.y > localThighTopY)
                        {
                            localThighTopY = tv.y;
                            bestTv = tv;
                        }
                    }
                    if (localThighTopY > float.NegativeInfinity)
                    {
                        float gap = bv.y - localThighTopY;
                        if (gap < minGap)
                        {
                            minGap = gap;
                            worstButtV = bv;
                            worstThighV = bestTv;
                        }
                    }
                }
            }
            return minGap < float.MaxValue ? minGap : (MeasureButtMinY(tmpBake) - 0.145f);
        }

        private float MeasureButtMinY(Mesh tmpBake)
        {
            float hipsZ = _hips.position.z;
            float hipsX = _hips.position.x;
            float hipsY = _hips.position.y;
            float buttMinY = float.MaxValue;
            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                var s = PartnerRenderers[ri];
                var verts = BakeWorldVerts(s, tmpBake);
                var pIdxs = (_pelvisVertIndicesPerRenderer != null && ri < _pelvisVertIndicesPerRenderer.Length)
                    ? _pelvisVertIndicesPerRenderer[ri] : null;
                if (pIdxs != null && pIdxs.Length > 0)
                {
                    for (int k = 0; k < pIdxs.Length; k++)
                    {
                        Vector3 v = verts[pIdxs[k]];
                        if (Mathf.Abs(v.z - hipsZ) < 0.14f && Mathf.Abs(v.x - hipsX) < 0.16f && v.y > hipsY - 0.18f)
                            if (v.y < buttMinY) buttMinY = v.y;
                    }
                }
                else
                {
                    for (int i = 0; i < verts.Length; i++)
                    {
                        Vector3 v = verts[i];
                        if (Mathf.Abs(v.z - hipsZ) < 0.14f && Mathf.Abs(v.x - hipsX) < 0.14f && v.y > hipsY - 0.16f)
                            if (v.y < buttMinY) buttMinY = v.y;
                    }
                }
            }
            return buttMinY < float.MaxValue ? buttMinY : hipsY - 0.09f;
        }

        /// <summary>
        /// Measures the exact live world-space anatomical midline crotch lowest point (apex) and the
        /// front/ventral pubic skin surface +3.0cm headward along the pelvis on the currently posed partner mesh.
        /// </summary>
        public void MeasureLiveCrotchPlus3cm(Mesh tmpBake, out Vector3 crotchApexWorld, out Vector3 crotchPlus3World)
        {
            if (!IsInitialized) throw new InvalidOperationException("SupinePartnerForearmBridgeSolver is not initialized.");
            Mesh m = tmpBake ?? new Mesh();
            try
            {
                MeasureCrotchPlus3cmAndButt(m, out crotchApexWorld, out crotchPlus3World, out _);
            }
            finally
            {
                if (tmpBake == null) UnityEngine.Object.DestroyImmediate(m);
            }
        }

        /// <summary>
        /// Measures the exact live world-space midline crotch front-curve surface point at
        /// <c>y = crotchApexWorld.y + upOffsetM</c> (exact triangle intersection on plane x = midX, y = targetY).
        /// </summary>
        public void MeasureLiveCrotchUpOffset(Mesh tmpBake, float upOffsetM, out Vector3 crotchApexWorld, out Vector3 crotchUpSkinWorld)
        {
            if (!IsInitialized) throw new InvalidOperationException("SupinePartnerForearmBridgeSolver is not initialized.");
            Mesh m = tmpBake ?? new Mesh();
            try
            {
                MeasureCrotchPlus3cmAndButt(m, out crotchApexWorld, out _, out _);
                float midX = 0.5f * (_negXUpperLeg.position.x + _posXUpperLeg.position.x);
                float targetY = crotchApexWorld.y + upOffsetM;
                float minValidZ = crotchApexWorld.z - 0.005f;
                float maxValidZ = _hips.position.z + 0.03f;

                float bestExactZ = float.PositiveInfinity;
                float bestNearZ = float.PositiveInfinity;
                float bestNearAbsX = float.PositiveInfinity;
                var segPts = new Vector3[3];

                for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                {
                    var s = PartnerRenderers[ri];
                    if (s == null || !s.enabled || s.sharedMesh == null) continue;
                    var verts = BakeWorldVerts(s, m);
                    var tris = m.triangles;
                    for (int ti = 0; ti + 2 < tris.Length; ti += 3)
                    {
                        Vector3 a = verts[tris[ti]];
                        Vector3 b = verts[tris[ti + 1]];
                        Vector3 c = verts[tris[ti + 2]];

                        float triMinY = Mathf.Min(a.y, Mathf.Min(b.y, c.y));
                        float triMaxY = Mathf.Max(a.y, Mathf.Max(b.y, c.y));
                        if (triMinY > targetY + 1e-5f || triMaxY < targetY - 1e-5f) continue;

                        float triMinX = Mathf.Min(a.x, Mathf.Min(b.x, c.x));
                        float triMaxX = Mathf.Max(a.x, Mathf.Max(b.x, c.x));
                        if (triMinX > midX + 0.016f || triMaxX < midX - 0.016f) continue;

                        float triMinZ = Mathf.Min(a.z, Mathf.Min(b.z, c.z));
                        float triMaxZ = Mathf.Max(a.z, Mathf.Max(b.z, c.z));
                        if (triMaxZ < minValidZ || triMinZ > maxValidZ) continue;

                        int nPts = 0;
                        void AddEdgeHit(Vector3 p0, Vector3 p1)
                        {
                            float d0 = p0.y - targetY;
                            float d1 = p1.y - targetY;
                            if ((d0 <= 1e-6f && d1 >= -1e-6f) || (d0 >= -1e-6f && d1 <= 1e-6f))
                            {
                                float denom = p1.y - p0.y;
                                float t = Mathf.Abs(denom) > 1e-6f ? Mathf.Clamp01((targetY - p0.y) / denom) : 0.5f;
                                Vector3 q = Vector3.Lerp(p0, p1, t);
                                if (nPts < 3) segPts[nPts++] = q;
                            }
                        }
                        AddEdgeHit(a, b);
                        AddEdgeHit(b, c);
                        AddEdgeHit(c, a);
                        if (nPts < 2) continue;

                        // Pick the two most separated points along X on the horizontal slice y = targetY
                        Vector3 q0 = segPts[0], q1 = segPts[1];
                        if (nPts == 3)
                        {
                            float d01 = Mathf.Abs(segPts[1].x - segPts[0].x);
                            float d12 = Mathf.Abs(segPts[2].x - segPts[1].x);
                            float d20 = Mathf.Abs(segPts[0].x - segPts[2].x);
                            if (d12 >= d01 && d12 >= d20) { q0 = segPts[1]; q1 = segPts[2]; }
                            else if (d20 >= d01 && d20 >= d12) { q0 = segPts[2]; q1 = segPts[0]; }
                        }

                        float sxMin = Mathf.Min(q0.x, q1.x);
                        float sxMax = Mathf.Max(q0.x, q1.x);
                        if (midX >= sxMin - 1e-4f && midX <= sxMax + 1e-4f)
                        {
                            float dx = q1.x - q0.x;
                            float u = Mathf.Abs(dx) > 1e-6f ? Mathf.Clamp01((midX - q0.x) / dx) : 0.5f;
                            float zHit = Mathf.Lerp(q0.z, q1.z, u);
                            if (zHit >= minValidZ && zHit <= maxValidZ && zHit < bestExactZ)
                                bestExactZ = zHit;
                        }
                        else
                        {
                            Vector3 qClose = Mathf.Abs(q0.x - midX) <= Mathf.Abs(q1.x - midX) ? q0 : q1;
                            float ax = Mathf.Abs(qClose.x - midX);
                            if (qClose.z >= minValidZ && qClose.z <= maxValidZ &&
                                (ax < bestNearAbsX - 0.002f || (Mathf.Abs(ax - bestNearAbsX) <= 0.002f && qClose.z < bestNearZ)))
                            {
                                bestNearAbsX = ax;
                                bestNearZ = qClose.z;
                            }
                        }
                    }
                }

                float finalZ = bestExactZ < float.PositiveInfinity
                    ? bestExactZ
                    : (bestNearZ < float.PositiveInfinity ? bestNearZ : crotchApexWorld.z + upOffsetM * 0.30f);
                crotchUpSkinWorld = new Vector3(midX, targetY, finalZ);
            }
            finally
            {
                if (tmpBake == null) UnityEngine.Object.DestroyImmediate(m);
            }
        }

        private void MeasureCrotchPlus3cmAndButt(Mesh tmpBake, out Vector3 crotchApexWorld, out Vector3 crotchPlus3World, out float buttMinY)
        {
            Vector3 boneGroin = 0.5f * (_negXUpperLeg.position + _posXUpperLeg.position);
            Vector3 hipsPos = _hips.position;
            float midX = boneGroin.x;

            // Pose-invariant pelvic frame:
            //   pelvisUp (toward head) = Hips -> Spine direction projected to YZ plane
            //   pelvisFront (toward belly/pubic skin) = perpendicular to pelvisUp with +Y component
            Vector3 pelvisUp = _spine.position - hipsPos;
            pelvisUp.x = 0f;
            if (pelvisUp.sqrMagnitude < 1e-6f) pelvisUp = Vector3.forward;
            else pelvisUp.Normalize();
            Vector3 pelvisFront = new Vector3(0f, pelvisUp.z, -pelvisUp.y).normalized;
            if (pelvisFront.y < 0f) pelvisFront = -pelvisFront;

            float minAlongUp = float.PositiveInfinity;
            crotchApexWorld = boneGroin;
            buttMinY = float.MaxValue;

            // Pass 1: find true anatomical midline crotch apex (minimum along pelvisUp) & buttMinY from pelvis-weighted vertices
            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                var s = PartnerRenderers[ri];
                var verts = BakeWorldVerts(s, tmpBake);
                var pIdxs = (_pelvisVertIndicesPerRenderer != null && ri < _pelvisVertIndicesPerRenderer.Length)
                    ? _pelvisVertIndicesPerRenderer[ri] : null;
                int count = (pIdxs != null && pIdxs.Length > 0) ? pIdxs.Length : verts.Length;
                for (int k = 0; k < count; k++)
                {
                    Vector3 v = verts[(pIdxs != null && pIdxs.Length > 0) ? pIdxs[k] : k];
                    Vector3 rel = v - hipsPos;
                    if (Mathf.Abs(rel.z) < 0.14f && Mathf.Abs(v.x - midX) < 0.16f && rel.y > -0.18f)
                    {
                        if (v.y < buttMinY) buttMinY = v.y;
                    }
                    if (Mathf.Abs(v.x - midX) < 0.015f)
                    {
                        float sUp = Vector3.Dot(rel, pelvisUp);
                        float sFr = Vector3.Dot(rel, pelvisFront);
                        // Stay within the true crotch/perineum zone (not belly or thighs)
                        if (sUp < 0.06f && sUp > -0.22f && sFr > -0.14f && sFr < 0.14f)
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

            // Pass 2: +3.0cm headward along pelvisUp from crotch apex -> find exact ventral/front pubic skin surface
            float targetSUp = minAlongUp + 0.030f;
            float maxFrontProj = float.NegativeInfinity;
            crotchPlus3World = crotchApexWorld + pelvisUp * 0.030f;

            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                var s = PartnerRenderers[ri];
                var verts = BakeWorldVerts(s, tmpBake);
                var pIdxs = (_pelvisVertIndicesPerRenderer != null && ri < _pelvisVertIndicesPerRenderer.Length)
                    ? _pelvisVertIndicesPerRenderer[ri] : null;
                int count = (pIdxs != null && pIdxs.Length > 0) ? pIdxs.Length : verts.Length;
                for (int k = 0; k < count; k++)
                {
                    Vector3 v = verts[(pIdxs != null && pIdxs.Length > 0) ? pIdxs[k] : k];
                    if (Mathf.Abs(v.x - midX) > 0.020f) continue;
                    Vector3 rel = v - hipsPos;
                    float sUp = Vector3.Dot(rel, pelvisUp);
                    if (Mathf.Abs(sUp - targetSUp) > 0.014f) continue;
                    float sFr = Vector3.Dot(rel, pelvisFront);
                    if (sFr > maxFrontProj)
                    {
                        maxFrontProj = sFr;
                        crotchPlus3World = new Vector3(midX, v.y, v.z);
                    }
                }
            }

            if (buttMinY >= float.MaxValue) buttMinY = hipsPos.y - 0.09f;
        }

        public struct ThighGrabConfig
        {
            public float GrabThighT;          // 0=hip, 1=knee along partner thigh (default 0.36)
            public float GrabWrapDeg;         // 0=underneath thigh, +65=lower-outer flank, +90=outer side (default 62)
            public float PalmHalfThicknessM;  // Offset from thigh surface to palm center (default 0.011m)
            public float PalmOffsetFromWristM;// Distance from wrist bone to palm center along finger axis (default 0.032m)
            public float ShoulderOutDeg;      // Gentle shoulder opening outward (default 14 deg)
            public float ShoulderDownDeg;     // Gentle shoulder drop relaxation (default 12 deg)
            public float ElbowOutDeg;         // Outward tilt of elbow IK pole from straight down (default 32 deg -> elbow sits BELOW & OUTSIDE thigh!)
            public float ElbowBackBias;       // Fore-aft Z bias of elbow pole (default +0.08 -> keeps elbow below/forward so forearm never crosses thigh!)
            public float FingerRadiusM;       // Finger pad half-thickness for exact skin contact (default 0.006m)
            public float ThumbRadiusM;        // Thumb pad half-thickness for exact skin contact (default 0.008m)
            public bool WrapUpFromUnder;      // When true, fingers always wrap UPWARD (+Y) from underneath -> outer -> upper-outer thigh

            public static ThighGrabConfig Default => new ThighGrabConfig
            {
                GrabThighT = 0.48f,
                GrabWrapDeg = 36f,
                PalmHalfThicknessM = 0.011f,
                PalmOffsetFromWristM = 0.032f,
                ShoulderOutDeg = 4f,
                ShoulderDownDeg = 26f,
                ElbowOutDeg = 4f,
                ElbowBackBias = -0.10f,
                FingerRadiusM = 0.006f,
                ThumbRadiusM = 0.008f,
                WrapUpFromUnder = true
            };
        }

        public struct ThighGrabDiag
        {
            public float LeftArmReachRatio;
            public float RightArmReachRatio;
            public float LeftPalmToThighSurfaceMm;
            public float RightPalmToThighSurfaceMm;
            public float LeftWristErrMm;
            public float RightWristErrMm;
            public float LeftWristBendDeg;
            public float RightWristBendDeg;
            public float LeftForearmMinClearMm;
            public float RightForearmMinClearMm;
            public float LeftThumbTipGapMm;
            public float RightThumbTipGapMm;
            public float LeftFingersMinGapMm;
            public float LeftFingersMaxGapMm;
            public float RightFingersMinGapMm;
            public float RightFingersMaxGapMm;
            public Vector3 LeftElbowWorld;
            public Vector3 RightElbowWorld;
            public Vector3 LeftHandWorld;
            public Vector3 RightHandWorld;
        }

        private bool _hasPrevLeftElbowPos;
        private bool _hasPrevRightElbowPos;
        private Vector3 _prevLeftElbowPos;
        private Vector3 _prevRightElbowPos;
        private bool _hasPrevLeftPalmAngles;
        private bool _hasPrevRightPalmAngles;
        private Vector2 _prevLeftPalmPitchRoll;
        private Vector2 _prevRightPalmPitchRoll;
        private bool _hasSeededLeftFingers;
        private bool _hasSeededRightFingers;
        private readonly System.Collections.Generic.Dictionary<HumanBodyBones, Vector3> _seedFingerArcAngles
            = new System.Collections.Generic.Dictionary<HumanBodyBones, Vector3>();

        private bool _hasLockedThighGrip;
        private Quaternion _lockedLShoulderLocalRot = Quaternion.identity;
        private Quaternion _lockedRShoulderLocalRot = Quaternion.identity;
        private Vector3 _lockedLWristLocalInThigh;
        private Quaternion _lockedLHandRotLocalInThigh = Quaternion.identity;
        private Vector3 _lockedRWristLocalInThigh;
        private Quaternion _lockedRHandRotLocalInThigh = Quaternion.identity;
        private readonly Quaternion[] _lockedFingerLocalRots = new Quaternion[30];

        private static readonly HumanBodyBones[] s_LockedFingerBoneOrder = new[]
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

        private sealed class BoneSkinSamples
        {
            public Vector3[] allLocalPts = Array.Empty<Vector3>();
            public Vector3[] coarseLocalPts = Array.Empty<Vector3>();
            public Vector3[] midShaftLocalPts = Array.Empty<Vector3>();
            public Vector3[] distalLocalPts = Array.Empty<Vector3>();
            public Vector3[] palmCenterLocalPts = Array.Empty<Vector3>();
            public Vector3[] idxSideLocalPts = Array.Empty<Vector3>();
            public Vector3[] litSideLocalPts = Array.Empty<Vector3>();
            // Exact bind-pose bone extension direction:
            // - On Proximal finger bones: stored in parent Hand local space (exact T-pose 0-deg MCP extension ray)
            // - On Intermediate/Distal bones: stored in this bone's own local space (exact T-pose 0-deg straight shaft ray)
            public Vector3 bindZeroDirLocal = Vector3.forward;
            public bool hasBindZeroDir;
        }

        private Animator _cachedHandSkinAnim;
        private readonly System.Collections.Generic.Dictionary<HumanBodyBones, BoneSkinSamples> _handSkinCache
            = new System.Collections.Generic.Dictionary<HumanBodyBones, BoneSkinSamples>();

        private void EnsureHandSkinCache(Animator anim)
        {
            if (anim == null || !anim.isHuman) return;
            if (_cachedHandSkinAnim == anim && _handSkinCache.Count > 0) return;
            _handSkinCache.Clear();
            _cachedHandSkinAnim = anim;

            Transform lHand = anim.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = anim.GetBoneTransform(HumanBodyBones.RightHand);
            if (lHand == null || rHand == null) return;

            SkinnedMeshRenderer bodySmr = null;
            var smrs = anim.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            int bestScore = -1;
            for (int i = 0; i < smrs.Length; i++)
            {
                var s = smrs[i];
                if (s == null || s.sharedMesh == null || s.bones == null || !s.gameObject.activeInHierarchy) continue;
                bool hasL = false, hasR = false;
                for (int bi = 0; bi < s.bones.Length; bi++)
                {
                    if (s.bones[bi] == lHand) hasL = true;
                    if (s.bones[bi] == rHand) hasR = true;
                }
                if (!hasL || !hasR) continue;
                int score = s.sharedMesh.vertexCount;
                if (s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0) score += 1000000;
                if (score > bestScore) { bestScore = score; bodySmr = s; }
            }
            if (bodySmr == null) return;

            var targetBones = new[]
            {
                HumanBodyBones.LeftHand, HumanBodyBones.RightHand,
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
            var trToHb = new System.Collections.Generic.Dictionary<Transform, HumanBodyBones>();
            var hbToTr = new System.Collections.Generic.Dictionary<HumanBodyBones, Transform>();
            foreach (var hb in targetBones)
            {
                Transform t = anim.GetBoneTransform(hb);
                if (t != null) { trToHb[t] = hb; hbToTr[hb] = t; }
            }
            var boneIdxToHb = new System.Collections.Generic.Dictionary<int, HumanBodyBones>();
            var hbToBoneIdx = new System.Collections.Generic.Dictionary<HumanBodyBones, int>();
            var smrBones = bodySmr.bones;
            var bindposes = bodySmr.sharedMesh.bindposes;
            for (int bi = 0; bi < smrBones.Length; bi++)
            {
                Transform b = smrBones[bi];
                if (b == null) continue;
                if (trToHb.TryGetValue(b, out var hb))
                {
                    boneIdxToHb[bi] = hb;
                    if (!hbToBoneIdx.ContainsKey(hb)) hbToBoneIdx[hb] = bi;
                }
                else if (b.parent != null && trToHb.TryGetValue(b.parent, out var pHb))
                {
                    boneIdxToHb[bi] = pHb;
                }
            }

            var perBoneLocal = new System.Collections.Generic.Dictionary<HumanBodyBones, System.Collections.Generic.List<Vector3>>();
            foreach (var hb in targetBones) perBoneLocal[hb] = new System.Collections.Generic.List<Vector3>(64);
            var leftHandAndProxWorld = new System.Collections.Generic.List<Vector3>(256);
            var rightHandAndProxWorld = new System.Collections.Generic.List<Vector3>(256);

            var tmpMesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                bool prevR = bodySmr.forceMatrixRecalculationPerRender;
                bool prevO = bodySmr.updateWhenOffscreen;
                bodySmr.forceMatrixRecalculationPerRender = true;
                bodySmr.updateWhenOffscreen = true;
                bodySmr.BakeMesh(tmpMesh, true);
                bodySmr.forceMatrixRecalculationPerRender = prevR;
                bodySmr.updateWhenOffscreen = prevO;

                var verts = tmpMesh.vertices;
                var bws = bodySmr.sharedMesh.boneWeights;
                Matrix4x4 l2w = bodySmr.transform.localToWorldMatrix;
                for (int vi = 0; vi < verts.Length && vi < bws.Length; vi++)
                {
                    var bw = bws[vi];
                    HumanBodyBones bestHb = HumanBodyBones.LastBone;
                    float bestW = 0.38f;
                    void CheckBw(int bIdx, float w)
                    {
                        if (w > bestW && boneIdxToHb.TryGetValue(bIdx, out var hb)) { bestW = w; bestHb = hb; }
                    }
                    CheckBw(bw.boneIndex0, bw.weight0);
                    CheckBw(bw.boneIndex1, bw.weight1);
                    CheckBw(bw.boneIndex2, bw.weight2);
                    CheckBw(bw.boneIndex3, bw.weight3);
                    if (bestHb != HumanBodyBones.LastBone && hbToTr.TryGetValue(bestHb, out Transform bt))
                    {
                        Vector3 wp = l2w.MultiplyPoint3x4(verts[vi]);
                        perBoneLocal[bestHb].Add(bt.InverseTransformPoint(wp));
                        if (bestHb == HumanBodyBones.LeftHand ||
                            bestHb == HumanBodyBones.LeftIndexProximal || bestHb == HumanBodyBones.LeftMiddleProximal ||
                            bestHb == HumanBodyBones.LeftRingProximal || bestHb == HumanBodyBones.LeftLittleProximal)
                        {
                            leftHandAndProxWorld.Add(wp);
                        }
                        else if (bestHb == HumanBodyBones.RightHand ||
                            bestHb == HumanBodyBones.RightIndexProximal || bestHb == HumanBodyBones.RightMiddleProximal ||
                            bestHb == HumanBodyBones.RightRingProximal || bestHb == HumanBodyBones.RightLittleProximal)
                        {
                            rightHandAndProxWorld.Add(wp);
                        }
                    }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(tmpMesh); }

            Vector3[] Subsample(System.Collections.Generic.List<Vector3> src, int maxCount)
            {
                if (src == null || src.Count == 0) return Array.Empty<Vector3>();
                if (src.Count <= maxCount) return src.ToArray();
                var res = new Vector3[maxCount];
                for (int i = 0; i < maxCount; i++)
                    res[i] = src[(int)((long)i * (src.Count - 1) / (maxCount - 1))];
                return res;
            }

            foreach (var hb in targetBones)
            {
                if (!hbToTr.TryGetValue(hb, out Transform bt)) continue;
                var pts = perBoneLocal[hb];
                if (pts.Count == 0) continue;

                // Determine primary distal axis in bone-local space
                Vector3 localAxis = Vector3.zero;
                if (hb == HumanBodyBones.LeftHand || hb == HumanBodyBones.RightHand)
                {
                    Transform mp = anim.GetBoneTransform(hb == HumanBodyBones.LeftHand ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                    if (mp != null) localAxis = bt.InverseTransformPoint(mp.position);
                }
                else if (bt.childCount > 0)
                {
                    localAxis = bt.GetChild(0).localPosition;
                }
                if (localAxis.sqrMagnitude < 1e-6f && bt.parent != null)
                {
                    Vector3 fromParent = bt.position - bt.parent.position;
                    if (fromParent.sqrMagnitude > 1e-6f)
                        localAxis = bt.InverseTransformDirection(fromParent.normalized);
                }
                if (localAxis.sqrMagnitude < 1e-6f)
                {
                    Vector3 sum = Vector3.zero;
                    for (int i = 0; i < pts.Count; i++) sum += pts[i];
                    localAxis = sum;
                }
                localAxis = localAxis.sqrMagnitude > 1e-6f ? localAxis.normalized : Vector3.forward;

                float maxProj = float.NegativeInfinity;
                float minProj = float.PositiveInfinity;
                for (int i = 0; i < pts.Count; i++)
                {
                    float pr = Vector3.Dot(pts[i], localAxis);
                    if (pr > maxProj) maxProj = pr;
                    if (pr < minProj) minProj = pr;
                }
                bool isHandBone = (hb == HumanBodyBones.LeftHand || hb == HumanBodyBones.RightHand);
                bool isDistal = hb.ToString().EndsWith("Distal", StringComparison.Ordinal);
                float cutFrac = isDistal ? 0.55f : 0.58f;
                float projCut = Mathf.Lerp(minProj, maxProj, cutFrac);
                float midLo = Mathf.Lerp(minProj, maxProj, 0.22f);
                float midHi = Mathf.Lerp(minProj, maxProj, 0.72f);
                float guardLo = Mathf.Lerp(minProj, maxProj, isHandBone ? 0.0f : 0.20f);
                var distList = new System.Collections.Generic.List<Vector3>(pts.Count);
                var midList = new System.Collections.Generic.List<Vector3>(pts.Count);
                var guardList = new System.Collections.Generic.List<Vector3>(pts.Count);
                for (int i = 0; i < pts.Count; i++)
                {
                    float pr = Vector3.Dot(pts[i], localAxis);
                    if (pr >= projCut) distList.Add(pts[i]);
                    if (pr >= midLo && pr <= midHi) midList.Add(pts[i]);
                    if (pr >= guardLo) guardList.Add(pts[i]);
                }
                if (distList.Count == 0) distList.AddRange(pts);
                if (midList.Count == 0) midList.AddRange(pts);
                if (guardList.Count == 0) guardList.AddRange(pts);

                var sample = new BoneSkinSamples
                {
                    allLocalPts = Subsample(guardList, 128),
                    coarseLocalPts = Subsample(guardList, 14),
                    midShaftLocalPts = Subsample(midList, 48),
                    distalLocalPts = Subsample(distList, 64),
                    bindZeroDirLocal = localAxis,
                    hasBindZeroDir = false
                };

                // Compute exact bind-T-pose 0.0-deg straight bone extension vector from sharedMesh.bindposes
                if (!isHandBone && bindposes != null && hbToBoneIdx.TryGetValue(hb, out int selfBi) && selfBi < bindposes.Length)
                {
                    bool isProx = hb.ToString().EndsWith("Proximal", StringComparison.Ordinal);
                    Matrix4x4 selfBindW2L = bindposes[selfBi];
                    Vector3 selfBindPos = selfBindW2L.inverse.GetColumn(3);
                    Vector3 bindWorldDir = Vector3.zero;
                    if (bt.childCount > 0 && trToHb.TryGetValue(bt.GetChild(0), out var childHb) &&
                        hbToBoneIdx.TryGetValue(childHb, out int childBi) && childBi < bindposes.Length)
                    {
                        Vector3 childBindPos = bindposes[childBi].inverse.GetColumn(3);
                        bindWorldDir = (childBindPos - selfBindPos).normalized;
                    }
                    else if (bt.parent != null && trToHb.TryGetValue(bt.parent, out var parHb) &&
                             hbToBoneIdx.TryGetValue(parHb, out int parBi) && parBi < bindposes.Length)
                    {
                        Vector3 parBindPos = bindposes[parBi].inverse.GetColumn(3);
                        bindWorldDir = (selfBindPos - parBindPos).normalized;
                    }
                    if (bindWorldDir.sqrMagnitude > 1e-6f)
                    {
                        if (isProx)
                        {
                            HumanBodyBones parentHandHb = hb.ToString().StartsWith("Left", StringComparison.Ordinal)
                                ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
                            if (hbToBoneIdx.TryGetValue(parentHandHb, out int handBi) && handBi < bindposes.Length)
                            {
                                sample.bindZeroDirLocal = bindposes[handBi].MultiplyVector(bindWorldDir).normalized;
                                sample.hasBindZeroDir = sample.bindZeroDirLocal.sqrMagnitude > 1e-6f;
                            }
                        }
                        else
                        {
                            sample.bindZeroDirLocal = selfBindW2L.MultiplyVector(bindWorldDir).normalized;
                            sample.hasBindZeroDir = sample.bindZeroDirLocal.sqrMagnitude > 1e-6f;
                        }
                    }
                }

                if (hb == HumanBodyBones.LeftHand || hb == HumanBodyBones.RightHand)
                {
                    bool isL = hb == HumanBodyBones.LeftHand;
                    Transform ip = anim.GetBoneTransform(isL ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
                    Transform mp = anim.GetBoneTransform(isL ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                    Transform lp = anim.GetBoneTransform(isL ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
                    if (ip != null && mp != null && lp != null)
                    {
                        Vector3 ipL = bt.InverseTransformPoint(ip.position);
                        Vector3 mpL = bt.InverseTransformPoint(mp.position);
                        Vector3 lpL = bt.InverseTransformPoint(lp.position);
                        Vector3 midKnuckleL = 0.5f * (ipL + lpL);
                        Vector3 sideDirL = (lpL - ipL).normalized;
                        float halfW = 0.5f * Vector3.Distance(ipL, lpL);
                        float palmLen = Mathf.Max(0.03f, mpL.magnitude);
                        Vector3 fngDirL = mpL / palmLen;
                        Vector3 palmInL = Vector3.Cross(fngDirL, sideDirL);
                        if (!isL) palmInL = -palmInL;
                        palmInL = palmInL.sqrMagnitude > 1e-6f ? palmInL.normalized : Vector3.up;

                        var centerL = new System.Collections.Generic.List<Vector3>(32);
                        var idxL = new System.Collections.Generic.List<Vector3>(32);
                        var litL = new System.Collections.Generic.List<Vector3>(32);
                        var spanWorld = isL ? leftHandAndProxWorld : rightHandAndProxWorld;
                        for (int i = 0; i < spanWorld.Count; i++)
                        {
                            Vector3 p = bt.InverseTransformPoint(spanWorld[i]);
                            float alongF = Vector3.Dot(p, fngDirL) / palmLen;
                            Vector3 chordPt = fngDirL * (alongF * palmLen);
                            // Keep strictly palmar-facing vertices (exclude back-of-hand dorsum)
                            if (Vector3.Dot(p - chordPt, palmInL) < 0.001f) continue;
                            float lat = Vector3.Dot(p - midKnuckleL, sideDirL);
                            // Strictly within 4-finger metacarpal span (exclude protruding outer thumb webbing)
                            if (lat < -halfW - 0.005f || lat > halfW + 0.006f) continue;
                            if (alongF >= 0.30f && alongF <= 0.72f)
                                centerL.Add(p);
                            // Balance Index/Middle/Ring MCP knuckles (along >= 0.76) with Little MCP knuckle (along >= 0.72)
                            // so Index, Middle, Ring, AND Little all seat within ~0..3.5mm simultaneously!
                            if (lat <= -0.25f * halfW && alongF >= 0.76f && alongF <= 1.12f)
                            {
                                idxL.Add(p);
                            }
                            else if (lat >= 0.28f * halfW && alongF >= 0.72f && alongF <= 1.10f)
                            {
                                litL.Add(p);
                            }
                        }
                        sample.palmCenterLocalPts = centerL.Count > 0 ? Subsample(centerL, 24) : sample.midShaftLocalPts;
                        sample.idxSideLocalPts = idxL.Count > 0 ? Subsample(idxL, 20) : sample.distalLocalPts;
                        sample.litSideLocalPts = litL.Count > 0 ? Subsample(litL, 20) : sample.distalLocalPts;
                    }
                }
                _handSkinCache[hb] = sample;
            }
            Debug.Log($"HAND_SKIN_CACHE: smr={bodySmr.name} cachedBones={_handSkinCache.Count}/32 LHand={(_handSkinCache.TryGetValue(HumanBodyBones.LeftHand, out var sLH) ? sLH.allLocalPts.Length : 0)} LMidP={(_handSkinCache.TryGetValue(HumanBodyBones.LeftMiddleProximal, out var sLMP) ? sLMP.allLocalPts.Length : 0)} LMidD={(_handSkinCache.TryGetValue(HumanBodyBones.LeftMiddleDistal, out var sLMD) ? sLMD.distalLocalPts.Length : 0)}");
        }

        public void ResetElbowHistory()
        {
            _hasPrevLeftElbowPos = false;
            _hasPrevRightElbowPos = false;
            _hasPrevLeftPalmAngles = false;
            _hasPrevRightPalmAngles = false;
            _hasSeededLeftFingers = false;
            _hasSeededRightFingers = false;
            _seedFingerArcAngles.Clear();
            _hasLockedThighGrip = false;
        }

        public void ClearLockedThighGrip()
        {
            _hasLockedThighGrip = false;
        }

        /// <summary>
        /// Captures the currently solved Milltina wrist, palm rotation, shoulder base, and all 30 finger local rotations
        /// rigidly in the partner's corresponding UpperLeg local space so subsequent cycle keyframes maintain a
        /// 100% steady, zero-jitter grip on the lifting thighs while smoothly solving only the 2-bone elbow trajectory.
        /// </summary>
        public void CaptureLockedThighGrip(Animator milltinaAnimator)
        {
            if (!IsInitialized || milltinaAnimator == null) return;
            Transform mLShoulder = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftShoulder);
            Transform mRShoulder = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightShoulder);
            Transform mLUpper = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform mRUpper = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform mLHand = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform mRHand = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightHand);
            if (mLUpper == null || mRUpper == null || mLHand == null || mRHand == null) return;

            bool leftArmIsNegX = mLUpper.position.x < mRUpper.position.x;
            Transform lPartnerThigh = leftArmIsNegX ? _negXUpperLeg : _posXUpperLeg;
            Transform rPartnerThigh = leftArmIsNegX ? _posXUpperLeg : _negXUpperLeg;
            if (lPartnerThigh == null || rPartnerThigh == null) return;

            _lockedLShoulderLocalRot = mLShoulder != null ? mLShoulder.localRotation : Quaternion.identity;
            _lockedRShoulderLocalRot = mRShoulder != null ? mRShoulder.localRotation : Quaternion.identity;
            _lockedLWristLocalInThigh = lPartnerThigh.InverseTransformPoint(mLHand.position);
            _lockedLHandRotLocalInThigh = Quaternion.Inverse(lPartnerThigh.rotation) * mLHand.rotation;
            _lockedRWristLocalInThigh = rPartnerThigh.InverseTransformPoint(mRHand.position);
            _lockedRHandRotLocalInThigh = Quaternion.Inverse(rPartnerThigh.rotation) * mRHand.rotation;

            for (int fi = 0; fi < s_LockedFingerBoneOrder.Length; fi++)
            {
                Transform ft = milltinaAnimator.GetBoneTransform(s_LockedFingerBoneOrder[fi]);
                _lockedFingerLocalRots[fi] = ft != null ? ft.localRotation : Quaternion.identity;
            }
            _hasLockedThighGrip = true;
        }

        /// <summary>
        /// Lightweight initializer for an already-posed external supine partner instance
        /// (used when recalibrating Milltina's hands/arms without altering saved partner poses).
        /// </summary>
        public void InitializeForExternalPosedPartner(GameObject partnerRoot)
        {
            if (partnerRoot == null) throw new ArgumentNullException(nameof(partnerRoot));
            PartnerRoot = partnerRoot;
            PartnerAnimator = partnerRoot.GetComponentInChildren<Animator>(true);
            if (PartnerAnimator == null || !PartnerAnimator.isHuman)
                throw new InvalidOperationException("Partner prefab lacks a valid Humanoid Animator.");
            PartnerRenderers = partnerRoot.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            foreach (var s in PartnerRenderers)
            {
                if (s != null) { s.forceMatrixRecalculationPerRender = true; s.updateWhenOffscreen = true; }
            }
            _hips = PartnerAnimator.GetBoneTransform(HumanBodyBones.Hips);
            _spine = PartnerAnimator.GetBoneTransform(HumanBodyBones.Spine);
            _chest = PartnerAnimator.GetBoneTransform(HumanBodyBones.Chest);
            _upperChest = PartnerAnimator.GetBoneTransform(HumanBodyBones.UpperChest);
            _neck = PartnerAnimator.GetBoneTransform(HumanBodyBones.Neck);
            Transform pLUL = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform pLLL = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform pLFt = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform pRUL = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            Transform pRLL = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            Transform pRFt = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightFoot);
            bool leftIsNegX = pLUL.position.x < pRUL.position.x;
            _negXUpperLeg = leftIsNegX ? pLUL : pRUL;
            _negXKnee     = leftIsNegX ? pLLL : pRLL;
            _negXFoot     = leftIsNegX ? pLFt : pRFt;
            _posXUpperLeg = leftIsNegX ? pRUL : pLUL;
            _posXKnee     = leftIsNegX ? pRLL : pLLL;
            _posXFoot     = leftIsNegX ? pRFt : pLFt;
            MeasuredThighRadiusM = 0.088f;
            MeasuredThighDistalRadiusM = 0.068f;
            IsInitialized = true;
            ResetElbowHistory();
        }

        /// <summary>
        /// Adjusts Milltina's shoulders, elbows, forearms, wrists, and all 5 fingers via analytical 2-bone Arm IK
        /// and exact thigh-surface-conforming phalanx solving so:
        ///   - Elbows sit cleanly below & outside the partner's thighs (zero forearm penetration)
        ///   - Forearm -> hand -> fingers flow with a natural, gentle wrist bend (< 25 deg)
        ///   - Palm, thumb, and all 4 fingers conform flush onto the partner's actual baked thigh skin surface.
        /// </summary>
        public ThighGrabDiag ApplyMilltinaThighGrabPose(Animator milltinaAnimator, ThighGrabConfig grabCfg)
        {
            if (!IsInitialized) throw new InvalidOperationException("SupinePartnerForearmBridgeSolver is not initialized.");
            if (milltinaAnimator == null) throw new ArgumentNullException(nameof(milltinaAnimator));
            EnsureHandSkinCache(milltinaAnimator);

            var diag = new ThighGrabDiag();

            Transform mLUpper = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform mRUpper = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            if (mLUpper == null || mRUpper == null) return diag;
            bool leftArmIsNegX = mLUpper.position.x < mRUpper.position.x;

            // Bake partner's live thigh mesh vertices & normals once so palm, forearm clearance, and all 5 fingers conform to true skin!
            var negThighVerts = new System.Collections.Generic.List<Vector3>(1024);
            var negThighNorms = new System.Collections.Generic.List<Vector3>(1024);
            var posThighVerts = new System.Collections.Generic.List<Vector3>(1024);
            var posThighNorms = new System.Collections.Generic.List<Vector3>(1024);
            var tmpBake = new Mesh();
            try
            {
                for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                {
                    var smr = PartnerRenderers[ri];
                    if (smr == null || smr.sharedMesh == null) continue;
                    var bones = smr.bones;
                    var negSet = new System.Collections.Generic.HashSet<int>();
                    var posSet = new System.Collections.Generic.HashSet<int>();
                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        // Strictly UpperLeg (thigh) only — exclude LowerLeg (shin/calf) which folds behind the knee!
                        if (bones[bi] == _negXUpperLeg) negSet.Add(bi);
                        if (bones[bi] == _posXUpperLeg) posSet.Add(bi);
                    }
                    var bws = smr.sharedMesh.boneWeights;
                    BakeWorldVertsAndNormals(smr, tmpBake, out Vector3[] verts, out Vector3[] norms);
                    for (int vi = 0; vi < verts.Length && vi < bws.Length; vi++)
                    {
                        var bw = bws[vi];
                        float wN = (negSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (negSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                   (negSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (negSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wN >= 0.35f) { negThighVerts.Add(verts[vi]); negThighNorms.Add(norms[vi]); }
                        float wP = (posSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (posSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                   (posSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (posSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wP >= 0.35f) { posThighVerts.Add(verts[vi]); posThighNorms.Add(norms[vi]); }
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpBake);
            }

            Vector3[] leftTargetVerts  = (leftArmIsNegX ? negThighVerts : posThighVerts).ToArray();
            Vector3[] leftTargetNorms  = (leftArmIsNegX ? negThighNorms : posThighNorms).ToArray();
            Vector3[] rightTargetVerts = (leftArmIsNegX ? posThighVerts : negThighVerts).ToArray();
            Vector3[] rightTargetNorms = (leftArmIsNegX ? posThighNorms : negThighNorms).ToArray();

            SolveSingleMilltinaLegGrabArm(
                milltinaAnimator, isLeftArm: true,
                partnerUpperLeg: leftArmIsNegX ? _negXUpperLeg : _posXUpperLeg,
                partnerKnee:     leftArmIsNegX ? _negXKnee     : _posXKnee,
                partnerFoot:     leftArmIsNegX ? _negXFoot     : _posXFoot,
                thighVerts:      leftTargetVerts,
                thighNorms:      leftTargetNorms,
                sideSign:        leftArmIsNegX ? -1f : +1f,
                grabCfg,
                out diag.LeftArmReachRatio, out diag.LeftPalmToThighSurfaceMm, out diag.LeftWristErrMm,
                out diag.LeftWristBendDeg, out diag.LeftForearmMinClearMm,
                out diag.LeftThumbTipGapMm, out diag.LeftFingersMinGapMm, out diag.LeftFingersMaxGapMm,
                out diag.LeftElbowWorld, out diag.LeftHandWorld);

            SolveSingleMilltinaLegGrabArm(
                milltinaAnimator, isLeftArm: false,
                partnerUpperLeg: leftArmIsNegX ? _posXUpperLeg : _negXUpperLeg,
                partnerKnee:     leftArmIsNegX ? _posXKnee     : _negXKnee,
                partnerFoot:     leftArmIsNegX ? _posXFoot     : _negXFoot,
                thighVerts:      rightTargetVerts,
                thighNorms:      rightTargetNorms,
                sideSign:        leftArmIsNegX ? +1f : -1f,
                grabCfg,
                out diag.RightArmReachRatio, out diag.RightPalmToThighSurfaceMm, out diag.RightWristErrMm,
                out diag.RightWristBendDeg, out diag.RightForearmMinClearMm,
                out diag.RightThumbTipGapMm, out diag.RightFingersMinGapMm, out diag.RightFingersMaxGapMm,
                out diag.RightElbowWorld, out diag.RightHandWorld);

            return diag;
        }

        private void SolveSingleMilltinaLegGrabArm(
            Animator anim,
            bool isLeftArm,
            Transform partnerUpperLeg,
            Transform partnerKnee,
            Transform partnerFoot,
            Vector3[] thighVerts,
            Vector3[] thighNorms,
            float sideSign,
            ThighGrabConfig cfg,
            out float reachRatio,
            out float palmToSurfaceMm,
            out float wristErrMm,
            out float wristBendDeg,
            out float forearmMinClearMm,
            out float thumbTipGapMm,
            out float fingersMinGapMm,
            out float fingersMaxGapMm,
            out Vector3 elbowW,
            out Vector3 handW)
        {
            reachRatio = 0f; palmToSurfaceMm = 0f; wristErrMm = 0f;
            wristBendDeg = 0f; forearmMinClearMm = 0f;
            thumbTipGapMm = 0f; fingersMinGapMm = 0f; fingersMaxGapMm = 0f;
            elbowW = Vector3.zero; handW = Vector3.zero;

            Transform shoulder = anim.GetBoneTransform(isLeftArm ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder);
            Transform upperArm = anim.GetBoneTransform(isLeftArm ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            Transform lowerArm = anim.GetBoneTransform(isLeftArm ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            Transform hand     = anim.GetBoneTransform(isLeftArm ? HumanBodyBones.LeftHand     : HumanBodyBones.RightHand);
            if (upperArm == null || lowerArm == null || hand == null || partnerUpperLeg == null || partnerKnee == null) return;

            // 1) Natural shoulder opening outward & slightly down so elbows drop cleanly below the partner's thighs
            //    Idempotency guard prevents repeated calls without an intervening Animator evaluation from accumulating rotation.
            if (shoulder != null)
            {
                if (isLeftArm)
                {
                    if (_hasSolvedMillLShoulder && _cachedMillLShoulder == shoulder &&
                        Quaternion.Angle(shoulder.localRotation, _lastSolvedMillLShoulderLocalRot) < 0.05f)
                    {
                        shoulder.localRotation = _baseMillLShoulderLocalRot;
                    }
                    else
                    {
                        _cachedMillLShoulder = shoulder;
                        _baseMillLShoulderLocalRot = shoulder.localRotation;
                    }
                }
                else
                {
                    if (_hasSolvedMillRShoulder && _cachedMillRShoulder == shoulder &&
                        Quaternion.Angle(shoulder.localRotation, _lastSolvedMillRShoulderLocalRot) < 0.05f)
                    {
                        shoulder.localRotation = _baseMillRShoulderLocalRot;
                    }
                    else
                    {
                        _cachedMillRShoulder = shoulder;
                        _baseMillRShoulderLocalRot = shoulder.localRotation;
                    }
                }

                if (Mathf.Abs(cfg.ShoulderOutDeg) > 0.01f)
                    shoulder.rotation = Quaternion.AngleAxis(-sideSign * cfg.ShoulderOutDeg, Vector3.up) * shoulder.rotation;
                if (Mathf.Abs(cfg.ShoulderDownDeg) > 0.01f)
                    shoulder.rotation = Quaternion.AngleAxis(-sideSign * cfg.ShoulderDownDeg, Vector3.forward) * shoulder.rotation;

                if (isLeftArm)
                {
                    _lastSolvedMillLShoulderLocalRot = shoulder.localRotation;
                    _hasSolvedMillLShoulder = true;
                }
                else
                {
                    _lastSolvedMillRShoulderLocalRot = shoulder.localRotation;
                    _hasSolvedMillRShoulder = true;
                }
            }

            // 2) Compute exact baked-skin contact point on partner's thigh at GrabThighT & GrabWrapDeg
            float t = Mathf.Clamp(cfg.GrabThighT, 0.18f, 0.80f);
            Vector3 thighA = partnerUpperLeg.position;
            Vector3 thighB = partnerKnee.position;
            Vector3 thighCenter = Vector3.Lerp(thighA, thighB, t);
            Vector3 thighDir = (thighB - thighA).normalized;

            Vector3 downPerp = Vector3.ProjectOnPlane(Vector3.down, thighDir);
            if (downPerp.sqrMagnitude < 1e-5f) downPerp = Vector3.down;
            downPerp.Normalize();

            Vector3 outPerp = Vector3.ProjectOnPlane(new Vector3(sideSign, 0f, 0f), thighDir);
            outPerp = Vector3.ProjectOnPlane(outPerp, downPerp);
            if (outPerp.sqrMagnitude < 1e-5f) outPerp = new Vector3(sideSign, 0f, 0f);
            outPerp.Normalize();

            float wrapRad = cfg.GrabWrapDeg * Mathf.Deg2Rad;
            Vector3 radialOut = (Mathf.Cos(wrapRad) * downPerp + Mathf.Sin(wrapRad) * outPerp).normalized;

            // Tangent wrapping around the thigh:
            //   WrapUpFromUnder (or GrabWrapDeg < 90): forearm passes UNDER thigh and hand wraps UPWARD (+Y) onto outer/upper-outer thigh
            //   Otherwise (GrabWrapDeg >= 90 from above): fingers wrap downward (-Y)
            Vector3 tangentWrap = Vector3.Cross(thighDir, radialOut).normalized;
            if (!cfg.WrapUpFromUnder && cfg.GrabWrapDeg >= 90f)
            {
                if (tangentWrap.y > 0f) tangentWrap = -tangentWrap;
            }
            else
            {
                if (tangentWrap.y < 0f) tangentWrap = -tangentWrap;
            }

            float thighTaper = Mathf.Clamp01((t - 0.30f) / 0.45f);
            float fallbackR = Mathf.Lerp(MeasuredThighRadiusM, MeasuredThighDistalRadiusM, thighTaper);

            // Build local thigh mesh subset around grab region (±16cm along thigh) for fast exact finger/knuckle conformance
            var localVertsList = new System.Collections.Generic.List<Vector3>(384);
            var localNormsList = new System.Collections.Generic.List<Vector3>(384);
            if (thighVerts != null && thighNorms != null && thighVerts.Length == thighNorms.Length)
            {
                for (int vi = 0; vi < thighVerts.Length; vi++)
                {
                    float along = Vector3.Dot(thighVerts[vi] - thighCenter, thighDir);
                    if (Mathf.Abs(along) <= 0.16f)
                    {
                        localVertsList.Add(thighVerts[vi]);
                        localNormsList.Add(thighNorms[vi]);
                    }
                }
            }
            Vector3[] localVerts = localVertsList.Count >= 16 ? localVertsList.ToArray() : thighVerts;
            Vector3[] localNorms = localNormsList.Count >= 16 ? localNormsList.ToArray() : thighNorms;

            // Keep smooth analytical radial framing for wrist/elbow/palm basis (zero frame-to-frame normal noise, MaxArmStep <= 2 deg)
            float rSkinAtPalm = MeasureThighSurfaceRadius(thighA, thighB, thighCenter, radialOut, thighVerts, fallbackR);
            Vector3 targetPalmPos = thighCenter + radialOut * (rSkinAtPalm + cfg.PalmHalfThicknessM);
            Vector3 targetPalmIn = -radialOut;

            // 3) Analytical 2-bone Arm IK: orient elbow pole BELOW & OUTSIDE the thigh so the forearm approaches
            //    from underneath-outside (never penetrating the thigh) and aligns naturally with the hand!
            Vector3 S = upperArm.position;
            float l1 = Vector3.Distance(upperArm.position, lowerArm.position);
            float l2 = Vector3.Distance(lowerArm.position, hand.position);
            if (l1 < 1e-4f || l2 < 1e-4f) return;

            if (_hasLockedThighGrip)
            {
                if (shoulder != null)
                {
                    shoulder.localRotation = isLeftArm ? _lockedLShoulderLocalRot : _lockedRShoulderLocalRot;
                    S = upperArm.position;
                }
                Vector3 lockedWristW = partnerUpperLeg.TransformPoint(isLeftArm ? _lockedLWristLocalInThigh : _lockedRWristLocalInThigh);
                Quaternion lockedHandRotW = partnerUpperLeg.rotation * (isLeftArm ? _lockedLHandRotLocalInThigh : _lockedRHandRotLocalInThigh);

                Vector3 toT = lockedWristW - S;
                float rawD = toT.magnitude;
                reachRatio = rawD / (l1 + l2);
                float dClamp = Mathf.Clamp(rawD, Mathf.Abs(l1 - l2) + 0.015f, (l1 + l2) * 0.992f);
                Vector3 uDir = rawD > 1e-5f ? (toT / rawD) : Vector3.down;
                float cA = Mathf.Clamp((l1 * l1 + dClamp * dClamp - l2 * l2) / (2f * l1 * dClamp), -1f, 1f);
                float sA = Mathf.Sqrt(Mathf.Max(0f, 1f - cA * cA));
                Vector3 wSolved = S + uDir * dClamp;

                Vector3 b1 = Vector3.ProjectOnPlane(new Vector3(sideSign, 0f, 0f), uDir);
                if (b1.sqrMagnitude < 1e-5f) b1 = Vector3.ProjectOnPlane(Vector3.forward, uDir);
                b1.Normalize();
                Vector3 b2 = Vector3.Cross(uDir, b1).normalized;

                float bestScore = float.NegativeInfinity;
                float bestAng = 0f;
                Vector3 bestE = S + uDir * (l1 * cA) + Vector3.ProjectOnPlane(new Vector3(sideSign, -0.5f, 0f), uDir).normalized * (l1 * sA);
                Vector3 footW = partnerFoot != null ? partnerFoot.position : (thighB + Vector3.down * 0.30f);
                bool hasPrevE = isLeftArm ? _hasPrevLeftElbowPos : _hasPrevRightElbowPos;
                Vector3 prevE = isLeftArm ? _prevLeftElbowPos : _prevRightElbowPos;
                const int nAngles = 72;
                for (int ai = 0; ai < nAngles; ai++)
                {
                    float ang = (ai / (float)nAngles) * Mathf.PI * 2f;
                    if (EvalElbowCandidate(ang, S, wSolved, uDir, b1, b2, l1, cA, sA, sideSign, thighA, thighB, footW, thighVerts, fallbackR, targetPalmIn, cfg.WrapUpFromUnder, hasPrevE, prevE, out Vector3 eCand, out float score))
                    {
                        if (score > bestScore) { bestScore = score; bestAng = ang; bestE = eCand; }
                    }
                }
                if (bestScore > float.NegativeInfinity)
                {
                    float stepRad = (Mathf.PI * 2f) / nAngles;
                    for (int ri = -10; ri <= 10; ri++)
                    {
                        float ang = bestAng + (ri / 10f) * stepRad;
                        if (EvalElbowCandidate(ang, S, wSolved, uDir, b1, b2, l1, cA, sA, sideSign, thighA, thighB, footW, thighVerts, fallbackR, targetPalmIn, cfg.WrapUpFromUnder, hasPrevE, prevE, out Vector3 eCand, out float score))
                        {
                            if (score > bestScore) { bestScore = score; bestE = eCand; }
                        }
                    }
                }
                if (isLeftArm) { _prevLeftElbowPos = bestE; _hasPrevLeftElbowPos = true; }
                else { _prevRightElbowPos = bestE; _hasPrevRightElbowPos = true; }

                ForearmLegGrabPartnerController.SolveLiveThighLockedArm(upperArm, lowerArm, hand, lockedWristW, bestE, lockedHandRotW);

                int fBase = isLeftArm ? 0 : 15;
                for (int fi = 0; fi < 15; fi++)
                {
                    Transform ft = anim.GetBoneTransform(s_LockedFingerBoneOrder[fBase + fi]);
                    if (ft != null) ft.localRotation = _lockedFingerLocalRots[fBase + fi];
                }

                Vector3 lockedForearmDir = (hand.position - lowerArm.position).normalized;
                Transform midP = anim.GetBoneTransform(isLeftArm ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                Vector3 lockedHandDir = midP != null ? (midP.position - hand.position).normalized : targetPalmIn;
                wristBendDeg = Vector3.Angle(lockedForearmDir, lockedHandDir);

                forearmMinClearMm = float.MaxValue;
                for (int fi = 0; fi <= 5; fi++)
                {
                    float tF = (fi / 5.0f) * 0.82f;
                    float taperedArmRadM = Mathf.Lerp(0.021f, 0.013f, tF);
                    Vector3 fp = Vector3.Lerp(lowerArm.position, hand.position, tF);
                    float signedClearM = ComputeSignedDistToThighSurface(fp, thighA, thighB, thighVerts, fallbackR) - taperedArmRadM;
                    if (signedClearM * 1000f < forearmMinClearMm) forearmMinClearMm = signedClearM * 1000f;
                }

                HumanBodyBones hHb = isLeftArm ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
                if (_handSkinCache.TryGetValue(hHb, out BoneSkinSamples hSamp) && hSamp.palmCenterLocalPts.Length > 0)
                    palmToSurfaceMm = EvalBoneSkinMinSignedDist(hand, hSamp.palmCenterLocalPts, localVerts, localNorms, thighA, thighB, fallbackR) * 1000f;
                else
                    palmToSurfaceMm = 0f;

                wristErrMm = Vector3.Distance(hand.position, lockedWristW) * 1000f;
                elbowW = lowerArm.position;
                handW = hand.position;
                return;
            }

            // Initial wrist base: keep smooth analytical circular-arc underside placement (keeps ArmShaft ~10..20mm, zero glute-skirt jump!),
            // then solve Joint 3D (wristRadialOffset, Pitch, Roll) so the 65mm rigid Hand straddles the curved thigh symmetrically
            // (PalmCenter flush ~0mm AND all 4 MCP knuckles flush ~0..1.5mm)!
            Vector3 targetFingerDir = tangentWrap;
            Vector3 wristRadialOut = radialOut;
            Vector3 targetWristPos;
            if (cfg.WrapUpFromUnder)
            {
                float arcStepDeg = 19f;
                float wristWrapRad = (cfg.GrabWrapDeg - arcStepDeg) * Mathf.Deg2Rad;
                wristRadialOut = (Mathf.Cos(wristWrapRad) * downPerp + Mathf.Sin(wristWrapRad) * outPerp).normalized;
                float rSkinAtWrist = MeasureThighSurfaceRadius(thighA, thighB, thighCenter, wristRadialOut, thighVerts, fallbackR);
                targetWristPos = thighCenter + wristRadialOut * (rSkinAtWrist + cfg.PalmHalfThicknessM + 0.002f);
                float wDistU = ComputeSignedDistToThighSurface(targetWristPos, thighA, thighB, thighVerts, fallbackR);
                float minWristClearU = cfg.PalmHalfThicknessM + 0.001f;
                if (wDistU < minWristClearU)
                    targetWristPos += wristRadialOut * (minWristClearU - wDistU);
            }
            else
            {
                targetWristPos = targetPalmPos - targetFingerDir * cfg.PalmOffsetFromWristM;
                float wDist = ComputeSignedDistToThighSurface(targetWristPos, thighA, thighB, thighVerts, fallbackR);
                float minWristClearM = cfg.PalmHalfThicknessM + 0.012f;
                if (wDist < minWristClearM)
                {
                    Vector3 segW = thighB - thighA;
                    float tSegW = Mathf.Clamp01(Vector3.Dot(targetWristPos - thighA, segW) / Mathf.Max(1e-6f, segW.sqrMagnitude));
                    Vector3 outW = targetWristPos - (thighA + segW * tSegW);
                    if (outW.sqrMagnitude > 1e-6f)
                        targetWristPos += outW.normalized * (minWristClearM - wDist);
                }
            }

            Transform idxProx = anim.GetBoneTransform(isLeftArm ? HumanBodyBones.LeftIndexProximal  : HumanBodyBones.RightIndexProximal);
            Transform midProx = anim.GetBoneTransform(isLeftArm ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            Transform litProx = anim.GetBoneTransform(isLeftArm ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
            HumanBodyBones handHb = isLeftArm ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand;
            _handSkinCache.TryGetValue(handHb, out BoneSkinSamples handSamples);

            Quaternion origUpperArmRot = upperArm.rotation;
            Quaternion origLowerArmRot = lowerArm.rotation;
            Quaternion origHandRot = hand.rotation;
            Vector3 baseTargetWristPos = targetWristPos;
            Vector3 E = Vector3.zero, W = Vector3.zero;
            Vector3 newForearmDir = Vector3.down;
            Vector3 knuckleAxis = Vector3.forward;
            float solvedBestP = 0f, solvedBestR = 0f;

            int totalSeatPasses = (cfg.WrapUpFromUnder && idxProx != null && midProx != null && litProx != null && handSamples != null) ? 2 : 1;
            for (int seatPass = 0; seatPass < totalSeatPasses; seatPass++)
            {
                if (seatPass > 0)
                {
                    upperArm.rotation = origUpperArmRot;
                    lowerArm.rotation = origLowerArmRot;
                    hand.rotation = origHandRot;
                    targetFingerDir = tangentWrap;
                }

                bool isFinalSeatPass = (seatPass == totalSeatPasses - 1);
                for (int armIter = 0; armIter < 2; armIter++)
                {
                    Vector3 toTarget = targetWristPos - S;
                    float rawDist = toTarget.magnitude;
                    reachRatio = rawDist / (l1 + l2);
                    float d = Mathf.Clamp(rawDist, Mathf.Abs(l1 - l2) + 0.02f, (l1 + l2) * 0.985f);
                    Vector3 u = rawDist > 1e-5f ? (toTarget / rawDist) : Vector3.down;

                    float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
                    float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));
                    W = S + u * d;

                    {
                        Vector3 b1 = Vector3.ProjectOnPlane(new Vector3(sideSign, 0f, 0f), u);
                        if (b1.sqrMagnitude < 1e-5f) b1 = Vector3.ProjectOnPlane(Vector3.forward, u);
                        b1.Normalize();
                        Vector3 b2 = Vector3.Cross(u, b1).normalized;

                        float bestScore = float.NegativeInfinity;
                        float bestAng = 0f;
                        Vector3 bestE = S + u * (l1 * cosA) + Vector3.ProjectOnPlane(new Vector3(sideSign, -0.5f, 0f), u).normalized * (l1 * sinA);
                        Vector3 footW = partnerFoot != null ? partnerFoot.position : (thighB + Vector3.down * 0.30f);
                        bool hasPrevE = isLeftArm ? _hasPrevLeftElbowPos : _hasPrevRightElbowPos;
                        Vector3 prevE = isLeftArm ? _prevLeftElbowPos : _prevRightElbowPos;
                        const int nAngles = 36;
                        for (int ai = 0; ai < nAngles; ai++)
                        {
                            float ang = (ai / (float)nAngles) * Mathf.PI * 2f;
                            if (EvalElbowCandidate(ang, S, W, u, b1, b2, l1, cosA, sinA, sideSign, thighA, thighB, footW, thighVerts, fallbackR, targetPalmIn, cfg.WrapUpFromUnder, hasPrevE, prevE, out Vector3 eCand, out float score))
                            {
                                if (score > bestScore)
                                {
                                    bestScore = score;
                                    bestAng = ang;
                                    bestE = eCand;
                                }
                            }
                        }
                        if (bestScore > float.NegativeInfinity)
                        {
                            float stepRad = (Mathf.PI * 2f) / nAngles;
                            for (int ri = -5; ri <= 5; ri++)
                            {
                                float ang = bestAng + (ri / 5f) * stepRad;
                                if (EvalElbowCandidate(ang, S, W, u, b1, b2, l1, cosA, sinA, sideSign, thighA, thighB, footW, thighVerts, fallbackR, targetPalmIn, cfg.WrapUpFromUnder, hasPrevE, prevE, out Vector3 eCand, out float score))
                                {
                                    if (score > bestScore)
                                    {
                                        bestScore = score;
                                        bestE = eCand;
                                    }
                                }
                            }
                        }
                        E = bestE;
                        if (isFinalSeatPass && armIter == 1)
                        {
                            if (isLeftArm) { _prevLeftElbowPos = E; _hasPrevLeftElbowPos = true; }
                            else { _prevRightElbowPos = E; _hasPrevRightElbowPos = true; }
                        }
                    }

                    if (armIter == 0)
                    {
                        Vector3 forearmApproach = (W - E).normalized;
                        Vector3 approachInTangent = Vector3.ProjectOnPlane(forearmApproach, targetPalmIn);
                        if (approachInTangent.sqrMagnitude > 1e-4f)
                        {
                            approachInTangent.Normalize();
                            float blend = cfg.WrapUpFromUnder ? 0.30f : 0.88f;
                            targetFingerDir = Vector3.Slerp(tangentWrap, approachInTangent, blend).normalized;
                            targetFingerDir = Vector3.ProjectOnPlane(targetFingerDir, targetPalmIn).normalized;
                            if (!cfg.WrapUpFromUnder)
                            {
                                targetWristPos = targetPalmPos - targetFingerDir * cfg.PalmOffsetFromWristM;
                                float wDist = ComputeSignedDistToThighSurface(targetWristPos, thighA, thighB, thighVerts, fallbackR);
                                float minWristClearM = cfg.PalmHalfThicknessM + 0.012f;
                                if (wDist < minWristClearM)
                                {
                                    Vector3 segW = thighB - thighA;
                                    float tSegW = Mathf.Clamp01(Vector3.Dot(targetWristPos - thighA, segW) / Mathf.Max(1e-6f, segW.sqrMagnitude));
                                    Vector3 outW = targetWristPos - (thighA + segW * tSegW);
                                    if (outW.sqrMagnitude > 1e-6f)
                                        targetWristPos += outW.normalized * (minWristClearM - wDist);
                                }
                            }
                        }
                    }
                }

                // Apply UpperArm & LowerArm rotations
                Vector3 curUpperDir = (lowerArm.position - upperArm.position).normalized;
                upperArm.rotation = Quaternion.FromToRotation(curUpperDir, (E - S).normalized) * upperArm.rotation;

                Vector3 curLowerDir = (hand.position - lowerArm.position).normalized;
                newForearmDir = (W - E).normalized;
                lowerArm.rotation = Quaternion.FromToRotation(curLowerDir, newForearmDir) * lowerArm.rotation;

                if (idxProx != null && midProx != null && litProx != null)
                {
                    Vector3 curFinger = (midProx.position - hand.position).normalized;
                    Vector3 idxToLit = (litProx.position - idxProx.position).normalized;
                    Vector3 curPalmIn = Vector3.Cross(curFinger, idxToLit);
                    if (!isLeftArm) curPalmIn = -curPalmIn;
                    if (curPalmIn.sqrMagnitude < 1e-5f) curPalmIn = Vector3.up;
                    curPalmIn.Normalize();

                    Vector3 curSide = Vector3.Cross(curPalmIn, curFinger).normalized;
                    curPalmIn = Vector3.Cross(curFinger, curSide).normalized;

                    Quaternion curBasis = Quaternion.LookRotation(curFinger, curPalmIn);
                    Quaternion tgtBasis = Quaternion.LookRotation(targetFingerDir, targetPalmIn);
                    Quaternion solvedHandWorldRot = tgtBasis * Quaternion.Inverse(curBasis) * hand.rotation;
                    hand.rotation = solvedHandWorldRot;

                    if (lowerArm != null)
                    {
                        Quaternion relLocal = Quaternion.Inverse(lowerArm.rotation) * solvedHandWorldRot;
                        Vector3 localForearmAxis = Quaternion.Inverse(lowerArm.rotation) * newForearmDir;
                        if (localForearmAxis.sqrMagnitude > 1e-6f)
                        {
                            localForearmAxis.Normalize();
                            Vector3 qv = new Vector3(relLocal.x, relLocal.y, relLocal.z);
                            Vector3 proj = Vector3.Project(qv, localForearmAxis);
                            Quaternion twistQ = new Quaternion(proj.x, proj.y, proj.z, relLocal.w);
                            float mag = Mathf.Sqrt(twistQ.x * twistQ.x + twistQ.y * twistQ.y + twistQ.z * twistQ.z + twistQ.w * twistQ.w);
                            if (mag > 1e-5f)
                            {
                                twistQ.x /= mag; twistQ.y /= mag; twistQ.z /= mag; twistQ.w /= mag;
                                if (twistQ.w < 0f) { twistQ.x = -twistQ.x; twistQ.y = -twistQ.y; twistQ.z = -twistQ.z; twistQ.w = -twistQ.w; }
                                twistQ.ToAngleAxis(out float twistAngleDeg, out Vector3 twistAxisLocal);
                                if (twistAngleDeg > 180f) twistAngleDeg -= 360f;
                                float sign = Vector3.Dot(twistAxisLocal, localForearmAxis) >= 0f ? 1f : -1f;
                                float shareDeg = Mathf.Clamp(sign * twistAngleDeg * 0.70f, -65f, 65f);
                                lowerArm.rotation = Quaternion.AngleAxis(shareDeg, newForearmDir) * lowerArm.rotation;
                                hand.rotation = solvedHandWorldRot;
                            }
                        }
                    }

                    knuckleAxis = (litProx.position - idxProx.position).normalized;
                    Vector3 handDir0 = (midProx.position - hand.position).normalized;
                    if (knuckleAxis.sqrMagnitude < 1e-5f) knuckleAxis = Vector3.Cross(handDir0, targetPalmIn).normalized;
                    if (Vector3.Dot(Quaternion.AngleAxis(15f, knuckleAxis) * handDir0, targetPalmIn) <
                        Vector3.Dot(Quaternion.AngleAxis(-15f, knuckleAxis) * handDir0, targetPalmIn))
                    {
                        knuckleAxis = -knuckleAxis;
                    }

                    if (handSamples != null && handSamples.palmCenterLocalPts.Length > 0)
                    {
                        Quaternion baseHandR = hand.rotation;
                        Vector3 baseHandPos = hand.position;
                        Vector3 rollAxis0 = handDir0.sqrMagnitude > 1e-5f ? handDir0 : Vector3.up;
                        bool hasPrevPR = isLeftArm ? _hasPrevLeftPalmAngles : _hasPrevRightPalmAngles;
                        Vector2 prevPR = isLeftArm ? _prevLeftPalmPitchRoll : _prevRightPalmPitchRoll;

                        const float tgtCenterM = 0.0004f;
                        const float tgtKnuckleM = 0.0006f;
                        const float centerPenLimM = -0.0032f;
                        const float allHandPenLimM = -0.0046f;

                        float EvalPalm3D(float wOffM, float pDeg, float rDeg)
                        {
                            hand.position = baseHandPos + wristRadialOut * wOffM;
                            hand.rotation = Quaternion.AngleAxis(rDeg, rollAxis0) * Quaternion.AngleAxis(pDeg, knuckleAxis) * baseHandR;
                            float dC = EvalBoneSkinMinSignedDist(hand, handSamples.palmCenterLocalPts, localVerts, localNorms, thighA, thighB, fallbackR);
                            float dI = EvalBoneSkinMinSignedDist(hand, handSamples.idxSideLocalPts, localVerts, localNorms, thighA, thighB, fallbackR);
                            float dL = EvalBoneSkinMinSignedDist(hand, handSamples.litSideLocalPts, localVerts, localNorms, thighA, thighB, fallbackR);
                            float dA = EvalBoneSkinMinSignedDist(hand, handSamples.allLocalPts, localVerts, localNorms, thighA, thighB, fallbackR);

                            float eC = dC - tgtCenterM;
                            float eI = dI - tgtKnuckleM;
                            float eL = dL - tgtKnuckleM;
                            float worstOuterKnuckle = Mathf.Max(Mathf.Max(0f, eI * 1.15f), Mathf.Max(0f, eL * 0.90f));
                            float c = (eC < 0f ? (-eC * 2.5f) : (eC * 1.6f)) * 1.4f
                                    + (eI < 0f ? (-eI * 2.6f) : (eI * 1.5f)) * 1.45f
                                    + (eL < 0f ? (-eL * 2.6f) : (eL * 1.3f)) * 1.05f
                                    + worstOuterKnuckle * 2.0f
                                    + Mathf.Abs(eI - eL) * 0.55f
                                    + (dC < centerPenLimM ? ((centerPenLimM - dC) * 18.0f) : 0f)
                                    + (dI < centerPenLimM ? ((centerPenLimM - dI) * 18.0f) : 0f)
                                    + (dL < centerPenLimM ? ((centerPenLimM - dL) * 18.0f) : 0f)
                                    + (dA < allHandPenLimM ? ((allHandPenLimM - dA) * 26.0f) : 0f)
                                    + Mathf.Abs(wOffM) * 0.06f
                                    + (Mathf.Abs(pDeg) + Mathf.Abs(rDeg)) * 0.000025f;
                            if (hasPrevPR)
                            {
                                float dp = pDeg - prevPR.x;
                                float dr = rDeg - prevPR.y;
                                c += (dp * dp + dr * dr) * 0.000008f;
                            }
                            return c;
                        }

                        if (!isFinalSeatPass)
                        {
                            // Pass 0: Joint 3D (wristRadialOffset, Pitch, Roll) search finds the exact straddling chord
                            // (keeping pitch <= 36 deg for natural WristBend while seating PalmCenter + Index & Little MCP knuckles flush!)
                            float bestWOff = 0f, bestP = 0f, bestR = 0f, bestCost = float.MaxValue;
                            float pMin = hasPrevPR ? Mathf.Max(-14f, prevPR.x - 10f) : -12f;
                            float pMax = hasPrevPR ? Mathf.Min(36f, prevPR.x + 10f) : 36f;
                            float rMin = hasPrevPR ? Mathf.Max(-28f, prevPR.y - 10f) : -26f;
                            float rMax = hasPrevPR ? Mathf.Min(28f, prevPR.y + 10f) : 26f;
                            int nP = hasPrevPR ? 8 : 13;
                            int nR = hasPrevPR ? 8 : 12;
                            for (int iw = 0; iw <= 6; iw++)
                            {
                                // Keep wOff >= -3mm so distal forearm shaft always maintains >= +3mm clearance (ArmShaft Pen = 0)
                                float wOff = Mathf.Lerp(-0.003f, 0.011f, iw / 6f);
                                for (int ip = 0; ip <= nP; ip++)
                                {
                                    float pDeg = Mathf.Lerp(pMin, pMax, (float)ip / nP);
                                    for (int ir = 0; ir <= nR; ir++)
                                    {
                                        float rDeg = Mathf.Lerp(rMin, rMax, (float)ir / nR);
                                        float c = EvalPalm3D(wOff, pDeg, rDeg);
                                        if (c < bestCost) { bestCost = c; bestWOff = wOff; bestP = pDeg; bestR = rDeg; }
                                    }
                                }
                            }
                            hand.position = baseHandPos;
                            targetWristPos = baseTargetWristPos + wristRadialOut * bestWOff;
                            solvedBestP = bestP;
                            solvedBestR = bestR;
                        }
                        else
                        {
                            // Pass 1: Fine 2D (Pitch, Roll) polish at the exact IK-solved wrist position
                            float bestP = solvedBestP, bestR = solvedBestR, bestCost = float.MaxValue;
                            float pLo = Mathf.Clamp(solvedBestP - 6f, -16f, 36f);
                            float pHi = Mathf.Clamp(solvedBestP + 6f, -16f, 36f);
                            float rLo = Mathf.Clamp(solvedBestR - 6f, -28f, 28f);
                            float rHi = Mathf.Clamp(solvedBestR + 6f, -28f, 28f);
                            for (int ip = 0; ip <= 10; ip++)
                            {
                                float pDeg = Mathf.Lerp(pLo, pHi, ip / 10f);
                                for (int ir = 0; ir <= 10; ir++)
                                {
                                    float rDeg = Mathf.Lerp(rLo, rHi, ir / 10f);
                                    float c = EvalPalm3D(0f, pDeg, rDeg);
                                    if (c < bestCost) { bestCost = c; bestP = pDeg; bestR = rDeg; }
                                }
                            }
                            hand.position = baseHandPos;
                            hand.rotation = Quaternion.AngleAxis(bestR, rollAxis0) * Quaternion.AngleAxis(bestP, knuckleAxis) * baseHandR;
                            if (isLeftArm) { _prevLeftPalmPitchRoll = new Vector2(bestP, bestR); _hasPrevLeftPalmAngles = true; }
                            else { _prevRightPalmPitchRoll = new Vector2(bestP, bestR); _hasPrevRightPalmAngles = true; }
                        }
                    }
                }
            }

            // Measure forearm-to-thigh clearance along 6 points (elbow->wrist) with realistic taper
            forearmMinClearMm = float.MaxValue;
            for (int fi = 0; fi <= 5; fi++)
            {
                float tF = (fi / 5.0f) * 0.82f;
                float taperedArmRadM = Mathf.Lerp(0.021f, 0.013f, tF);
                Vector3 fp = Vector3.Lerp(lowerArm.position, hand.position, tF);
                float signedClearM = ComputeSignedDistToThighSurface(fp, thighA, thighB, thighVerts, fallbackR) - taperedArmRadM;
                if (signedClearM * 1000f < forearmMinClearMm) forearmMinClearMm = signedClearM * 1000f;
            }

            if (idxProx != null && midProx != null && litProx != null)
            {
                Vector3 finalHandDir = (midProx.position - hand.position).normalized;
                Vector3 liveIdxToLit = (litProx.position - idxProx.position).normalized;
                Vector3 livePalmIn = Vector3.Cross(finalHandDir, liveIdxToLit);
                if (!isLeftArm) livePalmIn = -livePalmIn;
                livePalmIn = livePalmIn.sqrMagnitude > 1e-5f ? livePalmIn.normalized : targetPalmIn;
                Vector3 liveKnuckleAxis = liveIdxToLit.sqrMagnitude > 1e-5f ? liveIdxToLit : knuckleAxis;
                if (Vector3.Dot(Quaternion.AngleAxis(15f, liveKnuckleAxis) * finalHandDir, livePalmIn) <
                    Vector3.Dot(Quaternion.AngleAxis(-15f, liveKnuckleAxis) * finalHandDir, livePalmIn))
                {
                    liveKnuckleAxis = -liveKnuckleAxis;
                }
                wristBendDeg = Vector3.Angle(newForearmDir, finalHandDir);

                // Build compact near-hand thigh mesh subset (<= 11cm from hand/knuckles) so joint 3D finger arc solves in <1ms
                Vector3 handRegionCenter = 0.5f * (hand.position + midProx.position);
                var fngVertsList = new System.Collections.Generic.List<Vector3>(192);
                var fngNormsList = new System.Collections.Generic.List<Vector3>(192);
                for (int vi = 0; vi < localVerts.Length; vi++)
                {
                    if ((localVerts[vi] - handRegionCenter).sqrMagnitude <= 0.115f * 0.115f)
                    {
                        fngVertsList.Add(localVerts[vi]);
                        fngNormsList.Add(localNorms[vi]);
                    }
                }
                Vector3[] fngVerts = fngVertsList.Count >= 20 ? fngVertsList.ToArray() : localVerts;
                Vector3[] fngNorms = fngNormsList.Count >= 20 ? fngNormsList.ToArray() : localNorms;

                // 5) Conform all 4 fingers & thumb via Joint 3D Monotonic-Arc Solving from exact T-pose 0-deg straight reference:
                //    PIP (theta1 >= 0 deg) & DIP (theta2 >= 0 deg) are anatomically forbidden from bending backwards (zero swan-neck / Z-bend!).
                bool isSeeded = isLeftArm ? _hasSeededLeftFingers : _hasSeededRightFingers;
                float gIdx = ConformFingerSkinToThighMesh(anim, hand,
                    isLeftArm ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal,
                    isLeftArm ? HumanBodyBones.LeftIndexIntermediate : HumanBodyBones.RightIndexIntermediate,
                    isLeftArm ? HumanBodyBones.LeftIndexDistal : HumanBodyBones.RightIndexDistal,
                    liveKnuckleAxis, livePalmIn, thighA, thighB, fngVerts, fngNorms, fallbackR, isSeeded);
                float gMid = ConformFingerSkinToThighMesh(anim, hand,
                    isLeftArm ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal,
                    isLeftArm ? HumanBodyBones.LeftMiddleIntermediate : HumanBodyBones.RightMiddleIntermediate,
                    isLeftArm ? HumanBodyBones.LeftMiddleDistal : HumanBodyBones.RightMiddleDistal,
                    liveKnuckleAxis, livePalmIn, thighA, thighB, fngVerts, fngNorms, fallbackR, isSeeded);
                float gRng = ConformFingerSkinToThighMesh(anim, hand,
                    isLeftArm ? HumanBodyBones.LeftRingProximal : HumanBodyBones.RightRingProximal,
                    isLeftArm ? HumanBodyBones.LeftRingIntermediate : HumanBodyBones.RightRingIntermediate,
                    isLeftArm ? HumanBodyBones.LeftRingDistal : HumanBodyBones.RightRingDistal,
                    liveKnuckleAxis, livePalmIn, thighA, thighB, fngVerts, fngNorms, fallbackR, isSeeded);
                float gLit = ConformFingerSkinToThighMesh(anim, hand,
                    isLeftArm ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal,
                    isLeftArm ? HumanBodyBones.LeftLittleIntermediate : HumanBodyBones.RightLittleIntermediate,
                    isLeftArm ? HumanBodyBones.LeftLittleDistal : HumanBodyBones.RightLittleDistal,
                    liveKnuckleAxis, livePalmIn, thighA, thighB, fngVerts, fngNorms, fallbackR, isSeeded);

                fingersMinGapMm = Mathf.Min(Mathf.Min(gIdx, gMid), Mathf.Min(gRng, gLit));
                fingersMaxGapMm = Mathf.Max(Mathf.Max(gIdx, gMid), Mathf.Max(gRng, gLit));

                // Thumb: wrap naturally onto the exact thigh surface with strictly non-hyperextending MCP & IP joints (>= 0 deg)
                thumbTipGapMm = ConformThumbSkinToThighMesh(anim, isLeftArm,
                    livePalmIn, thighA, thighB, fngVerts, fngNorms, fallbackR, isSeeded);

                if (!isSeeded)
                {
                    if (isLeftArm) _hasSeededLeftFingers = true;
                    else _hasSeededRightFingers = true;
                }
            }

            if (handSamples != null && handSamples.palmCenterLocalPts.Length > 0)
            {
                palmToSurfaceMm = EvalBoneSkinMinSignedDist(hand, handSamples.palmCenterLocalPts, localVerts, localNorms, thighA, thighB, fallbackR) * 1000f;
            }
            else
            {
                Vector3 actualPalmPos = midProx != null
                    ? Vector3.Lerp(hand.position, midProx.position, 0.55f)
                    : (hand.position + targetFingerDir * cfg.PalmOffsetFromWristM);
                palmToSurfaceMm = ComputeExactSignedDistToThighMesh(actualPalmPos, localVerts, localNorms, thighA, thighB, fallbackR, out _, out _) * 1000f;
            }
            wristErrMm = Vector3.Distance(hand.position, targetWristPos) * 1000f;
            elbowW = lowerArm.position;
            handW = hand.position;
        }

        private static bool EvalElbowCandidate(
            float ang,
            Vector3 S, Vector3 W, Vector3 u, Vector3 b1, Vector3 b2,
            float l1, float cosA, float sinA, float sideSign,
            Vector3 thighA, Vector3 thighB, Vector3 footW, Vector3[] thighVerts, float fallbackR,
            Vector3 targetPalmIn, bool wrapUpFromUnder,
            bool hasPrevE, Vector3 prevE,
            out Vector3 eCand, out float score)
        {
            Vector3 vCand = Mathf.Cos(ang) * b1 + Mathf.Sin(ang) * b2;
            eCand = S + u * (l1 * cosA) + vCand * (l1 * sinA);
            score = float.NegativeInfinity;

            if (sideSign * eCand.x < (wrapUpFromUnder ? 0.062f : 0.080f)) return false;
            if (eCand.y > S.y - (wrapUpFromUnder ? 0.05f : 0.02f)) return false;

            float minClearMm = float.MaxValue;
            float underThighPenalty = 0f;
            Vector3 seg = thighB - thighA;
            float segLenSq = Mathf.Max(1e-6f, seg.sqrMagnitude);
            Vector3 shinSeg = footW - thighB;
            float shinLenSq = Mathf.Max(1e-6f, shinSeg.sqrMagnitude);

            // Check forearm shaft (E -> 82% toward W, excluding wrist joint seated flush on thigh) against partner thigh & shin
            for (int fi = 0; fi <= 5; fi++)
            {
                float tF = (fi / 5.0f) * 0.80f;
                float radM = Mathf.Lerp(0.030f, 0.017f, tF);
                Vector3 fp = Vector3.Lerp(eCand, W, tF);
                float cMm = (ComputeSignedDistToThighSurface(fp, thighA, thighB, thighVerts, fallbackR) - radM) * 1000f;
                if (cMm < minClearMm) minClearMm = cMm;

                float tSh = Mathf.Clamp01(Vector3.Dot(fp - thighB, shinSeg) / shinLenSq);
                Vector3 onShin = thighB + shinSeg * tSh;
                float shinR = Mathf.Lerp(0.052f, 0.036f, tSh);
                float cShinMm = (Vector3.Distance(fp, onShin) - shinR - radM) * 1000f;
                if (cShinMm < minClearMm) minClearMm = cShinMm;

                if (wrapUpFromUnder && fi >= 1 && fi <= 4)
                {
                    float tSeg = Mathf.Clamp01(Vector3.Dot(fp - thighA, seg) / segLenSq);
                    Vector3 onAx = thighA + seg * tSeg;
                    if (fp.y > onAx.y - 0.004f)
                        underThighPenalty += (fp.y - (onAx.y - 0.004f)) * 500f;
                }
            }

            // Also check upper arm (S -> E) against partner thigh skin & shin capsule
            for (int ui = 1; ui <= 5; ui++)
            {
                float tU = ui / 5.0f;
                float radM = Mathf.Lerp(0.030f, 0.026f, tU);
                Vector3 up = Vector3.Lerp(S, eCand, tU);
                float cMm = (ComputeSignedDistToThighSurface(up, thighA, thighB, thighVerts, fallbackR) - radM) * 1000f;
                if (cMm < minClearMm) minClearMm = cMm;

                float tSh = Mathf.Clamp01(Vector3.Dot(up - thighB, shinSeg) / shinLenSq);
                Vector3 onShin = thighB + shinSeg * tSh;
                float shinR = Mathf.Lerp(0.052f, 0.036f, tSh);
                float cShinMm = (Vector3.Distance(up, onShin) - shinR - radM) * 1000f;
                if (cShinMm < minClearMm) minClearMm = cShinMm;
            }

            Vector3 fDir = (W - eCand).normalized;
            Vector3 fTan = Vector3.ProjectOnPlane(fDir, targetPalmIn);
            float wbDeg = fTan.sqrMagnitude > 1e-4f ? Vector3.Angle(fDir, fTan.normalized) : 90f;

            float tE = Mathf.Clamp01(Vector3.Dot(eCand - thighA, seg) / segLenSq);
            Vector3 onThighAtE = thighA + seg * tE;
            float clearTerm = minClearMm < 0f ? (minClearMm * 45.0f) : (Mathf.Min(minClearMm, 12f) * 3.0f);
            float outwardBonus = wrapUpFromUnder ? 0f : (Mathf.Clamp(sideSign * eCand.x, 0f, 0.35f) * 15f);
            float highElbowPen = wrapUpFromUnder ? Mathf.Max(0f, eCand.y - (onThighAtE.y + 0.015f)) * 4000f : Mathf.Max(0f, eCand.y - 0.42f) * 40f;
            float fwdElbowPen = wrapUpFromUnder ? Mathf.Max(0f, eCand.z - (W.z + 0.015f)) * 4000f : 0f;
            float temporalPen = hasPrevE ? Vector3.Distance(eCand, prevE) * 1400f : 0f;
            score = clearTerm + outwardBonus - underThighPenalty - wbDeg * 0.45f - highElbowPen - fwdElbowPen - temporalPen;
            return true;
        }

        private static float EvalBoneSkinMinSignedDist(
            Transform bone, Vector3[] localPts,
            Vector3[] verts, Vector3[] norms, Vector3 thighA, Vector3 thighB, float fallbackR)
        {
            if (bone == null || localPts == null || localPts.Length == 0) return 999f;
            Matrix4x4 l2w = bone.localToWorldMatrix;
            float minD = float.MaxValue;
            for (int i = 0; i < localPts.Length; i++)
            {
                Vector3 wp = l2w.MultiplyPoint3x4(localPts[i]);
                float d = ComputeExactSignedDistToThighMesh(wp, verts, norms, thighA, thighB, fallbackR, out _, out _);
                if (d < minD) minD = d;
            }
            return minD;
        }

        private float ConformPhalanxSkinAroundAxis(
            Transform bone, HumanBodyBones hb, Vector3 curlAxis,
            Vector3[] verts, Vector3[] norms, Vector3 thighA, Vector3 thighB, float fallbackR,
            float minDeg, float maxDeg, float targetGapM = 0.0005f, float penLimitM = -0.0022f)
        {
            if (bone == null || curlAxis.sqrMagnitude < 1e-5f) return 0f;
            if (!_handSkinCache.TryGetValue(hb, out BoneSkinSamples samples) || samples.distalLocalPts.Length == 0)
                return 0f;
            curlAxis.Normalize();
            Quaternion baseRot = bone.rotation;
            float baseAllD = EvalBoneSkinMinSignedDist(bone, samples.allLocalPts, verts, norms, thighA, thighB, fallbackR);
            float effAllPenLimit = Mathf.Min(penLimitM, baseAllD - 0.0004f);

            float bestDeg = 0f;
            float bestCost = float.MaxValue;
            const int steps = 24;
            float EvalCost(float deg)
            {
                bone.rotation = Quaternion.AngleAxis(deg, curlAxis) * baseRot;
                float dDist = EvalBoneSkinMinSignedDist(bone, samples.distalLocalPts, verts, norms, thighA, thighB, fallbackR);
                float dMid = samples.midShaftLocalPts.Length > 0
                    ? EvalBoneSkinMinSignedDist(bone, samples.midShaftLocalPts, verts, norms, thighA, thighB, fallbackR)
                    : dDist;
                float dAll = EvalBoneSkinMinSignedDist(bone, samples.allLocalPts, verts, norms, thighA, thighB, fallbackR);
                float errD = dDist - targetGapM;
                float errM = dMid - targetGapM;
                float c = (errD < 0f ? (-errD * 3.2f) : (errD * 1.4f))
                        + (errM < 0f ? (-errM * 2.4f) : (errM * 0.9f))
                        + (dDist < penLimitM ? ((penLimitM - dDist) * 18.0f) : 0f)
                        + (dMid < penLimitM ? ((penLimitM - dMid) * 16.0f) : 0f)
                        + (dAll < effAllPenLimit ? ((effAllPenLimit - dAll) * 14.0f) : 0f)
                        + Mathf.Abs(deg) * 0.00004f;
                return c;
            }
            for (int s = 0; s <= steps; s++)
            {
                float deg = Mathf.Lerp(minDeg, maxDeg, (float)s / steps);
                float c = EvalCost(deg);
                if (c < bestCost) { bestCost = c; bestDeg = deg; }
            }
            float lo = Mathf.Max(minDeg, bestDeg - (maxDeg - minDeg) / steps);
            float hi = Mathf.Min(maxDeg, bestDeg + (maxDeg - minDeg) / steps);
            for (int r = 0; r <= 8; r++)
            {
                float deg = Mathf.Lerp(lo, hi, r / 8f);
                float c = EvalCost(deg);
                if (c < bestCost) { bestCost = c; bestDeg = deg; }
            }
            bone.rotation = Quaternion.AngleAxis(bestDeg, curlAxis) * baseRot;
            return EvalBoneSkinMinSignedDist(bone, samples.distalLocalPts, verts, norms, thighA, thighB, fallbackR) * 1000f;
        }

        private float ConformFingerSkinToThighMesh(
            Animator anim,
            Transform hand,
            HumanBodyBones bProx, HumanBodyBones bInter, HumanBodyBones bDist,
            Vector3 knuckleAxis, Vector3 handPalmIn,
            Vector3 thighA, Vector3 thighB, Vector3[] verts, Vector3[] norms, float fallbackR,
            bool useSeededPose)
        {
            Transform t0 = anim.GetBoneTransform(bProx);
            Transform t1 = anim.GetBoneTransform(bInter);
            Transform t2 = anim.GetBoneTransform(bDist);
            if (t0 == null || t1 == null || hand == null) return 0f;

            _handSkinCache.TryGetValue(bProx, out var s0);
            _handSkinCache.TryGetValue(bInter, out var s1);
            _handSkinCache.TryGetValue(bDist, out var s2);
            if (s0 == null || s1 == null) return 0f;

            // 1) Orient invariant anatomical knuckle hinge axis so +deg flexes palm->finger INWARD toward handPalmIn
            Vector3 ax = knuckleAxis.normalized;
            Vector3 zeroRefDirW = (s0.hasBindZeroDir)
                ? hand.TransformDirection(s0.bindZeroDirLocal).normalized
                : (t0.position - hand.position).normalized;
            Vector3 refProj = Vector3.ProjectOnPlane(zeroRefDirW, ax);
            if (refProj.sqrMagnitude < 1e-6f) refProj = zeroRefDirW;
            refProj.Normalize();
            if (Vector3.Dot(Quaternion.AngleAxis(15f, ax) * refProj, handPalmIn) <
                Vector3.Dot(Quaternion.AngleAxis(-15f, ax) * refProj, handPalmIn))
            {
                ax = -ax;
            }

            // 2) Top-down plane-projected straightening around ax ONLY (0.000 deg roll change!)
            //    Establishes exact anatomical (MCP=0, PIP=0, DIP=0) flat-extended reference pose!
            Vector3 seg0Proj = Vector3.ProjectOnPlane(t1.position - t0.position, ax);
            if (seg0Proj.sqrMagnitude > 1e-6f)
            {
                float cur0 = Vector3.SignedAngle(refProj, seg0Proj.normalized, ax);
                t0.rotation = Quaternion.AngleAxis(-cur0, ax) * t0.rotation;
            }
            if (t2 != null)
            {
                Vector3 s0Now = Vector3.ProjectOnPlane(t1.position - t0.position, ax);
                Vector3 s1Now = Vector3.ProjectOnPlane(t2.position - t1.position, ax);
                if (s0Now.sqrMagnitude > 1e-6f && s1Now.sqrMagnitude > 1e-6f)
                {
                    float cur1 = Vector3.SignedAngle(s0Now.normalized, s1Now.normalized, ax);
                    t1.rotation = Quaternion.AngleAxis(-cur1, ax) * t1.rotation;
                }
                Vector3 s1After = Vector3.ProjectOnPlane(t2.position - t1.position, ax);
                Vector3 rawDir2 = (s2 != null && s2.hasBindZeroDir)
                    ? t2.TransformDirection(s2.bindZeroDirLocal)
                    : (t2.childCount > 0 ? (t2.GetChild(0).position - t2.position) : (t2.position - t1.position));
                Vector3 s2Now = Vector3.ProjectOnPlane(rawDir2, ax);
                if (s1After.sqrMagnitude > 1e-6f && s2Now.sqrMagnitude > 1e-6f)
                {
                    float cur2 = Vector3.SignedAngle(s1After.normalized, s2Now.normalized, ax);
                    t2.rotation = Quaternion.AngleAxis(-cur2, ax) * t2.rotation;
                }
            }

            Quaternion zeroLocal0 = t0.localRotation;
            Quaternion zeroLocal1 = t1.localRotation;
            Quaternion zeroLocal2 = t2 != null ? t2.localRotation : Quaternion.identity;
            Vector3 localAx0 = (Quaternion.Inverse(t0.rotation) * ax).normalized;
            Vector3 localAx1 = (Quaternion.Inverse(t1.rotation) * ax).normalized;
            Vector3 localAx2 = t2 != null ? (Quaternion.Inverse(t2.rotation) * ax).normalized : Vector3.right;

            // 3) Joint 3D (th0, th1, th2) monotonic-arc search:
            //    th0 in [-2..58] (MCP), th1 in [0..64] (PIP >= 0: NEVER bends backwards!), th2 in [0..58] (DIP >= 0: NEVER bends backwards!)
            const float minTh0 = -2f, maxTh0 = 58f;
            const float minTh1 = 0f,  maxTh1 = 64f;
            const float minTh2 = 0f,  maxTh2 = 58f;
            const float tgtM = 0.0004f;
            const float penLimM = -0.0033f;

            bool hasSeed = useSeededPose && _seedFingerArcAngles.TryGetValue(bProx, out _);
            Vector3 seedA = hasSeed ? _seedFingerArcAngles[bProx] : new Vector3(20f, 18f, 14f);

            float EvalArc(float th0, float th1, float th2, bool fine)
            {
                t0.localRotation = zeroLocal0 * Quaternion.AngleAxis(th0, localAx0);
                t1.localRotation = zeroLocal1 * Quaternion.AngleAxis(th1, localAx1);
                if (t2 != null) t2.localRotation = zeroLocal2 * Quaternion.AngleAxis(th2, localAx2);

                float cost = 0f;
                if (!fine)
                {
                    float d0 = EvalBoneSkinMinSignedDist(t0, s0.coarseLocalPts, verts, norms, thighA, thighB, fallbackR);
                    float d1 = EvalBoneSkinMinSignedDist(t1, s1.coarseLocalPts, verts, norms, thighA, thighB, fallbackR);
                    float d2 = (t2 != null && s2 != null) ? EvalBoneSkinMinSignedDist(t2, s2.coarseLocalPts, verts, norms, thighA, thighB, fallbackR) : d1;

                    float e0 = d0 - tgtM, e1 = d1 - tgtM, e2 = d2 - tgtM;
                    cost = (e0 < 0f ? (-e0 * 2.4f) : (e0 * 1.0f))
                         + (e1 < 0f ? (-e1 * 2.8f) : (e1 * 1.5f))
                         + (e2 < 0f ? (-e2 * 3.0f) : (e2 * 1.6f))
                         + (d0 < penLimM ? ((penLimM - d0) * 26.0f) : 0f)
                         + (d1 < penLimM ? ((penLimM - d1) * 28.0f) : 0f)
                         + (d2 < penLimM ? ((penLimM - d2) * 28.0f) : 0f);
                }
                else
                {
                    float d0M = EvalBoneSkinMinSignedDist(t0, s0.midShaftLocalPts, verts, norms, thighA, thighB, fallbackR);
                    float d0D = EvalBoneSkinMinSignedDist(t0, s0.distalLocalPts, verts, norms, thighA, thighB, fallbackR);
                    float d0A = EvalBoneSkinMinSignedDist(t0, s0.allLocalPts, verts, norms, thighA, thighB, fallbackR);

                    float d1M = EvalBoneSkinMinSignedDist(t1, s1.midShaftLocalPts, verts, norms, thighA, thighB, fallbackR);
                    float d1D = EvalBoneSkinMinSignedDist(t1, s1.distalLocalPts, verts, norms, thighA, thighB, fallbackR);
                    float d1A = EvalBoneSkinMinSignedDist(t1, s1.allLocalPts, verts, norms, thighA, thighB, fallbackR);

                    float d2M = (t2 != null && s2 != null) ? EvalBoneSkinMinSignedDist(t2, s2.midShaftLocalPts, verts, norms, thighA, thighB, fallbackR) : d1D;
                    float d2D = (t2 != null && s2 != null) ? EvalBoneSkinMinSignedDist(t2, s2.distalLocalPts, verts, norms, thighA, thighB, fallbackR) : d1D;
                    float d2A = (t2 != null && s2 != null) ? EvalBoneSkinMinSignedDist(t2, s2.allLocalPts, verts, norms, thighA, thighB, fallbackR) : d1A;

                    float ScorePad(float d, float w) { float e = d - tgtM; return (e < 0f ? (-e * 2.6f) : (e * 1.4f)) * w; }
                    cost = ScorePad(d0M, 0.7f) + ScorePad(d0D, 1.0f)
                         + ScorePad(d1M, 1.2f) + ScorePad(d1D, 1.4f)
                         + ScorePad(d2M, 1.3f) + ScorePad(d2D, 1.6f)
                         + (d0A < penLimM ? ((penLimM - d0A) * 26.0f) : 0f)
                         + (d1A < penLimM ? ((penLimM - d1A) * 28.0f) : 0f)
                         + (d2A < penLimM ? ((penLimM - d2A) * 28.0f) : 0f);
                }

                // Natural anatomical arc harmony (smooth progressive curve MCP -> PIP -> DIP, zero stiff kinks)
                float diff1 = th1 - th0 * 0.85f;
                float diff2 = th2 - th1 * 0.80f;
                cost += (diff1 * diff1 + diff2 * diff2) * 0.0000018f
                      + (th0 * th0 + th1 * th1 + th2 * th2) * 0.0000004f;
                if (hasSeed)
                {
                    float s0d = th0 - seedA.x, s1d = th1 - seedA.y, s2d = th2 - seedA.z;
                    cost += (s0d * s0d + s1d * s1d + s2d * s2d) * 0.000006f;
                }
                return cost;
            }

            float lo0 = hasSeed ? Mathf.Max(minTh0, seedA.x - 10f) : minTh0;
            float hi0 = hasSeed ? Mathf.Min(maxTh0, seedA.x + 10f) : maxTh0;
            float lo1 = hasSeed ? Mathf.Max(minTh1, seedA.y - 10f) : minTh1;
            float hi1 = hasSeed ? Mathf.Min(maxTh1, seedA.y + 10f) : maxTh1;
            float lo2 = hasSeed ? Mathf.Max(minTh2, seedA.z - 12f) : minTh2;
            float hi2 = hasSeed ? Mathf.Min(maxTh2, seedA.z + 12f) : maxTh2;
            int n0 = hasSeed ? 6 : 12;
            int n1 = hasSeed ? 6 : 10;
            int n2 = t2 != null ? (hasSeed ? 6 : 8) : 0;

            float best0 = Mathf.Clamp(seedA.x, minTh0, maxTh0);
            float best1 = Mathf.Clamp(seedA.y, minTh1, maxTh1);
            float best2 = Mathf.Clamp(seedA.z, minTh2, maxTh2);
            float bestCost = float.MaxValue;

            for (int i0 = 0; i0 <= n0; i0++)
            {
                float a0 = Mathf.Lerp(lo0, hi0, (float)i0 / n0);
                for (int i1 = 0; i1 <= n1; i1++)
                {
                    float a1 = Mathf.Lerp(lo1, hi1, (float)i1 / n1);
                    for (int i2 = 0; i2 <= n2; i2++)
                    {
                        float a2 = n2 > 0 ? Mathf.Lerp(lo2, hi2, (float)i2 / n2) : 0f;
                        float c = EvalArc(a0, a1, a2, fine: false);
                        if (c < bestCost) { bestCost = c; best0 = a0; best1 = a1; best2 = a2; }
                    }
                }
            }

            // Coordinate-wise fine polish (2 passes) on full inner-pad & guard vertex sets, strictly respecting >= 0 deg PIP/DIP!
            bestCost = EvalArc(best0, best1, best2, fine: true);
            float win0 = (hi0 - lo0) / Mathf.Max(1, n0);
            float win1 = (hi1 - lo1) / Mathf.Max(1, n1);
            float win2 = n2 > 0 ? ((hi2 - lo2) / n2) : 0f;
            for (int pass = 0; pass < 3; pass++)
            {
                float cur0 = best0;
                for (int k = -4; k <= 4; k++)
                {
                    float cand = Mathf.Clamp(cur0 + (k / 4f) * win0, minTh0, maxTh0);
                    float c = EvalArc(cand, best1, best2, fine: true);
                    if (c < bestCost) { bestCost = c; best0 = cand; }
                }
                float cur1 = best1;
                for (int k = -4; k <= 4; k++)
                {
                    float cand = Mathf.Clamp(cur1 + (k / 4f) * win1, minTh1, maxTh1);
                    float c = EvalArc(best0, cand, best2, fine: true);
                    if (c < bestCost) { bestCost = c; best1 = cand; }
                }
                if (t2 != null)
                {
                    float cur2 = best2;
                    for (int k = -4; k <= 4; k++)
                    {
                        float cand = Mathf.Clamp(cur2 + (k / 4f) * win2, minTh2, maxTh2);
                        float c = EvalArc(best0, best1, cand, fine: true);
                        if (c < bestCost) { bestCost = c; best2 = cand; }
                    }
                }
                win0 *= 0.4f; win1 *= 0.4f; win2 *= 0.4f;
            }

            t0.localRotation = zeroLocal0 * Quaternion.AngleAxis(best0, localAx0);
            t1.localRotation = zeroLocal1 * Quaternion.AngleAxis(best1, localAx1);
            if (t2 != null) t2.localRotation = zeroLocal2 * Quaternion.AngleAxis(best2, localAx2);

            if (!useSeededPose)
                _seedFingerArcAngles[bProx] = new Vector3(best0, best1, best2);

            return (t2 != null && s2 != null && s2.distalLocalPts.Length > 0)
                ? EvalBoneSkinMinSignedDist(t2, s2.distalLocalPts, verts, norms, thighA, thighB, fallbackR) * 1000f
                : EvalBoneSkinMinSignedDist(t1, s1.distalLocalPts, verts, norms, thighA, thighB, fallbackR) * 1000f;
        }

        private float ConformThumbSkinToThighMesh(
            Animator anim, bool isLeftArm,
            Vector3 handPalmIn,
            Vector3 thighA, Vector3 thighB, Vector3[] verts, Vector3[] norms, float fallbackR,
            bool useSeededPose)
        {
            HumanBodyBones b0 = isLeftArm ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal;
            HumanBodyBones b1 = isLeftArm ? HumanBodyBones.LeftThumbIntermediate : HumanBodyBones.RightThumbIntermediate;
            HumanBodyBones b2 = isLeftArm ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal;
            Transform t0 = anim.GetBoneTransform(b0);
            Transform t1 = anim.GetBoneTransform(b1);
            Transform t2 = anim.GetBoneTransform(b2);
            if (t0 == null || t1 == null) return 0f;

            _handSkinCache.TryGetValue(b0, out var s0);
            _handSkinCache.TryGetValue(b1, out var s1);
            _handSkinCache.TryGetValue(b2, out var s2);
            if (s0 == null || s1 == null) return 0f;

            ComputeExactSignedDistToThighMesh(t0.position, verts, norms, thighA, thighB, fallbackR, out _, out Vector3 n0);
            Vector3 inDir = Vector3.Slerp(handPalmIn, -n0, 0.55f).normalized;
            Vector3 seg0Init = (t1.position - t0.position).normalized;
            Vector3 ax = Vector3.Cross(seg0Init, inDir);
            if (ax.sqrMagnitude < 1e-5f) ax = Vector3.Cross(seg0Init, handPalmIn);
            if (ax.sqrMagnitude < 1e-5f) return 0f;
            ax.Normalize();
            if (Vector3.Dot(Quaternion.AngleAxis(15f, ax) * seg0Init, inDir) <
                Vector3.Dot(Quaternion.AngleAxis(-15f, ax) * seg0Init, inDir))
            {
                ax = -ax;
            }

            // Straighten thumb MCP (t1) and IP (t2) to exact 0.0-deg collinear extension around ax so thumb joints NEVER bend backwards!
            if (t2 != null)
            {
                Vector3 s0Now = Vector3.ProjectOnPlane(t1.position - t0.position, ax);
                Vector3 s1Now = Vector3.ProjectOnPlane(t2.position - t1.position, ax);
                if (s0Now.sqrMagnitude > 1e-6f && s1Now.sqrMagnitude > 1e-6f)
                {
                    float cur1 = Vector3.SignedAngle(s0Now.normalized, s1Now.normalized, ax);
                    t1.rotation = Quaternion.AngleAxis(-cur1, ax) * t1.rotation;
                }
                Vector3 s1After = Vector3.ProjectOnPlane(t2.position - t1.position, ax);
                Vector3 rawDir2 = (s2 != null && s2.hasBindZeroDir)
                    ? t2.TransformDirection(s2.bindZeroDirLocal)
                    : (t2.childCount > 0 ? (t2.GetChild(0).position - t2.position) : (t2.position - t1.position));
                Vector3 s2Now = Vector3.ProjectOnPlane(rawDir2, ax);
                if (s1After.sqrMagnitude > 1e-6f && s2Now.sqrMagnitude > 1e-6f)
                {
                    float cur2 = Vector3.SignedAngle(s1After.normalized, s2Now.normalized, ax);
                    t2.rotation = Quaternion.AngleAxis(-cur2, ax) * t2.rotation;
                }
            }

            Quaternion baseLocal0 = t0.localRotation;
            Quaternion zeroLocal1 = t1.localRotation;
            Quaternion zeroLocal2 = t2 != null ? t2.localRotation : Quaternion.identity;
            Vector3 localAx0 = (Quaternion.Inverse(t0.rotation) * ax).normalized;
            Vector3 localAx1 = (Quaternion.Inverse(t1.rotation) * ax).normalized;
            Vector3 localAx2 = t2 != null ? (Quaternion.Inverse(t2.rotation) * ax).normalized : Vector3.right;

            const float minTh0 = -22f, maxTh0 = 44f;
            const float minTh1 = 0f,   maxTh1 = 52f; // Thumb MCP >= 0 deg (never backwards!)
            const float minTh2 = 0f,   maxTh2 = 54f; // Thumb IP  >= 0 deg (never backwards!)
            const float tgtM = 0.0005f;
            const float penLimM = -0.0033f;

            bool hasSeed = useSeededPose && _seedFingerArcAngles.TryGetValue(b0, out _);
            Vector3 seedA = hasSeed ? _seedFingerArcAngles[b0] : new Vector3(8f, 14f, 12f);

            float EvalThumbArc(float th0, float th1, float th2, bool fine)
            {
                t0.localRotation = baseLocal0 * Quaternion.AngleAxis(th0, localAx0);
                t1.localRotation = zeroLocal1 * Quaternion.AngleAxis(th1, localAx1);
                if (t2 != null) t2.localRotation = zeroLocal2 * Quaternion.AngleAxis(th2, localAx2);

                float d0 = EvalBoneSkinMinSignedDist(t0, fine ? s0.distalLocalPts : s0.coarseLocalPts, verts, norms, thighA, thighB, fallbackR);
                float d1 = EvalBoneSkinMinSignedDist(t1, fine ? s1.distalLocalPts : s1.coarseLocalPts, verts, norms, thighA, thighB, fallbackR);
                float d2 = (t2 != null && s2 != null) ? EvalBoneSkinMinSignedDist(t2, fine ? s2.distalLocalPts : s2.coarseLocalPts, verts, norms, thighA, thighB, fallbackR) : d1;
                float d1A = fine ? EvalBoneSkinMinSignedDist(t1, s1.allLocalPts, verts, norms, thighA, thighB, fallbackR) : d1;
                float d2A = (fine && t2 != null && s2 != null) ? EvalBoneSkinMinSignedDist(t2, s2.allLocalPts, verts, norms, thighA, thighB, fallbackR) : d2;

                float e0 = d0 - tgtM, e1 = d1 - tgtM, e2 = d2 - tgtM;
                float cost = (e0 < 0f ? (-e0 * 2.2f) : (e0 * 0.9f))
                           + (e1 < 0f ? (-e1 * 2.6f) : (e1 * 1.4f))
                           + (e2 < 0f ? (-e2 * 2.8f) : (e2 * 1.6f))
                           + (d0 < penLimM ? ((penLimM - d0) * 24.0f) : 0f)
                           + (d1A < penLimM ? ((penLimM - d1A) * 26.0f) : 0f)
                           + (d2A < penLimM ? ((penLimM - d2A) * 26.0f) : 0f)
                           + ((th2 - th1 * 0.85f) * (th2 - th1 * 0.85f)) * 0.0000018f
                           + (th0 * th0 + th1 * th1 + th2 * th2) * 0.0000004f;
                if (hasSeed)
                {
                    float s0d = th0 - seedA.x, s1d = th1 - seedA.y, s2d = th2 - seedA.z;
                    cost += (s0d * s0d + s1d * s1d + s2d * s2d) * 0.000006f;
                }
                return cost;
            }

            float lo0 = hasSeed ? Mathf.Max(minTh0, seedA.x - 8f) : minTh0;
            float hi0 = hasSeed ? Mathf.Min(maxTh0, seedA.x + 8f) : maxTh0;
            float lo1 = hasSeed ? Mathf.Max(minTh1, seedA.y - 8f) : minTh1;
            float hi1 = hasSeed ? Mathf.Min(maxTh1, seedA.y + 8f) : maxTh1;
            float lo2 = hasSeed ? Mathf.Max(minTh2, seedA.z - 10f) : minTh2;
            float hi2 = hasSeed ? Mathf.Min(maxTh2, seedA.z + 10f) : maxTh2;
            int steps0 = hasSeed ? 4 : 8, steps1 = hasSeed ? 4 : 7, steps2 = t2 != null ? (hasSeed ? 4 : 6) : 0;

            float best0 = Mathf.Clamp(seedA.x, minTh0, maxTh0);
            float best1 = Mathf.Clamp(seedA.y, minTh1, maxTh1);
            float best2 = Mathf.Clamp(seedA.z, minTh2, maxTh2);
            float bestCost = float.MaxValue;
            for (int i0 = 0; i0 <= steps0; i0++)
            {
                float a0 = Mathf.Lerp(lo0, hi0, (float)i0 / steps0);
                for (int i1 = 0; i1 <= steps1; i1++)
                {
                    float a1 = Mathf.Lerp(lo1, hi1, (float)i1 / steps1);
                    for (int i2 = 0; i2 <= steps2; i2++)
                    {
                        float a2 = steps2 > 0 ? Mathf.Lerp(lo2, hi2, (float)i2 / steps2) : 0f;
                        float c = EvalThumbArc(a0, a1, a2, fine: false);
                        if (c < bestCost) { bestCost = c; best0 = a0; best1 = a1; best2 = a2; }
                    }
                }
            }
            bestCost = EvalThumbArc(best0, best1, best2, fine: true);
            float w0 = (hi0 - lo0) / Mathf.Max(1, steps0), w1 = (hi1 - lo1) / Mathf.Max(1, steps1), w2 = steps2 > 0 ? ((hi2 - lo2) / steps2) : 0f;
            for (int k = -4; k <= 4; k++) { float cand = Mathf.Clamp(best0 + (k / 4f) * w0, minTh0, maxTh0); float c = EvalThumbArc(cand, best1, best2, true); if (c < bestCost) { bestCost = c; best0 = cand; } }
            for (int k = -4; k <= 4; k++) { float cand = Mathf.Clamp(best1 + (k / 4f) * w1, minTh1, maxTh1); float c = EvalThumbArc(best0, cand, best2, true); if (c < bestCost) { bestCost = c; best1 = cand; } }
            if (t2 != null) for (int k = -4; k <= 4; k++) { float cand = Mathf.Clamp(best2 + (k / 4f) * w2, minTh2, maxTh2); float c = EvalThumbArc(best0, best1, cand, true); if (c < bestCost) { bestCost = c; best2 = cand; } }

            t0.localRotation = baseLocal0 * Quaternion.AngleAxis(best0, localAx0);
            t1.localRotation = zeroLocal1 * Quaternion.AngleAxis(best1, localAx1);
            if (t2 != null) t2.localRotation = zeroLocal2 * Quaternion.AngleAxis(best2, localAx2);

            if (!useSeededPose)
                _seedFingerArcAngles[b0] = new Vector3(best0, best1, best2);

            return (t2 != null && s2 != null && s2.distalLocalPts.Length > 0)
                ? EvalBoneSkinMinSignedDist(t2, s2.distalLocalPts, verts, norms, thighA, thighB, fallbackR) * 1000f
                : EvalBoneSkinMinSignedDist(t1, s1.distalLocalPts, verts, norms, thighA, thighB, fallbackR) * 1000f;
        }

        private static bool SampleExactThighSurfaceAlongDir(
            Vector3 thighA, Vector3 thighB, Vector3 axisPoint, Vector3 radialOutDir,
            Vector3[] verts, Vector3[] norms, float fallbackRadius,
            out Vector3 surfPt, out Vector3 surfNrm)
        {
            surfPt = axisPoint + radialOutDir * fallbackRadius;
            surfNrm = radialOutDir;
            if (verts == null || verts.Length == 0) return false;
            Vector3 thighDir = (thighB - thighA).normalized;
            float maxR = -1f;
            int bestIdx = -1;
            // Pick the OUTERMOST skin vertex tightly aligned with radialOutDir so interior/concave verts never pull the hand inside!
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 rel = verts[i] - axisPoint;
                float along = Vector3.Dot(rel, thighDir);
                if (Mathf.Abs(along) > 0.022f) continue;
                Vector3 radVec = rel - thighDir * along;
                float rLen = radVec.magnitude;
                if (rLen < 0.025f || rLen > 0.16f) continue;
                float align = Vector3.Dot(radVec / rLen, radialOutDir);
                if (align < 0.92f) continue;
                if (rLen > maxR) { maxR = rLen; bestIdx = i; }
            }
            if (bestIdx >= 0)
            {
                surfPt = verts[bestIdx];
                surfNrm = (norms != null && bestIdx < norms.Length && norms[bestIdx].sqrMagnitude > 1e-6f)
                    ? norms[bestIdx]
                    : radialOutDir;
                if (Vector3.Dot(surfNrm, radialOutDir) < 0f) surfNrm = radialOutDir;
                return true;
            }
            return false;
        }

        private static float ComputeExactSignedDistToThighMesh(
            Vector3 p, Vector3[] verts, Vector3[] norms,
            Vector3 thighA, Vector3 thighB, float fallbackRadius,
            out Vector3 nearestPt, out Vector3 nearestNrm)
        {
            nearestPt = p;
            nearestNrm = Vector3.up;
            if (verts == null || verts.Length == 0 || norms == null || norms.Length != verts.Length)
            {
                Vector3 seg = thighB - thighA;
                float tSeg = Mathf.Clamp01(Vector3.Dot(p - thighA, seg) / Mathf.Max(1e-6f, seg.sqrMagnitude));
                Vector3 onAxis = thighA + seg * tSeg;
                Vector3 rad = p - onAxis;
                float distAx = rad.magnitude;
                nearestNrm = distAx > 1e-5f ? (rad / distAx) : Vector3.up;
                nearestPt = onAxis + nearestNrm * fallbackRadius;
                return distAx - fallbackRadius;
            }

            float bestD2 = float.MaxValue;
            int bestI = 0;
            for (int i = 0; i < verts.Length; i++)
            {
                float d2 = (p - verts[i]).sqrMagnitude;
                if (d2 < bestD2) { bestD2 = d2; bestI = i; }
            }
            nearestPt = verts[bestI];
            nearestNrm = norms[bestI];
            float dist = Mathf.Sqrt(bestD2);
            float signedDepth = Vector3.Dot(p - nearestPt, nearestNrm);
            return (dist < 0.095f && signedDepth < 0f) ? signedDepth : dist;
        }

        private static float ConformFingerToThighMesh(
            Animator anim,
            HumanBodyBones bProx,
            HumanBodyBones bInter,
            HumanBodyBones bDist,
            Vector3 handPalmIn,
            Vector3 thighA, Vector3 thighB, Vector3[] verts, Vector3[] norms, float fallbackR, float baseFingerPadM)
        {
            Transform t0 = anim.GetBoneTransform(bProx);
            Transform t1 = anim.GetBoneTransform(bInter);
            Transform t2 = anim.GetBoneTransform(bDist);
            if (t0 == null || t1 == null) return 0f;

            float padProx = baseFingerPadM;
            float padInter = baseFingerPadM * 0.86f;
            float padTip = baseFingerPadM * 0.72f;

            ComputeExactSignedDistToThighMesh(t0.position, verts, norms, thighA, thighB, fallbackR, out _, out Vector3 n0);
            Vector3 in0 = Vector3.Slerp(handPalmIn, -n0, 0.35f).normalized;
            ConformPhalanxToMesh(t0, t1, in0, verts, norms, thighA, thighB, fallbackR, padProx, -35f, 75f, checkMidpoint: true);

            if (t2 != null)
            {
                ComputeExactSignedDistToThighMesh(t1.position, verts, norms, thighA, thighB, fallbackR, out _, out Vector3 n1);
                Vector3 in1 = Vector3.Slerp(handPalmIn, -n1, 0.45f).normalized;
                ConformPhalanxToMesh(t1, t2, in1, verts, norms, thighA, thighB, fallbackR, padInter, -15f, 85f, checkMidpoint: true);

                ComputeExactSignedDistToThighMesh(t2.position, verts, norms, thighA, thighB, fallbackR, out _, out Vector3 n2);
                Vector3 in2 = Vector3.Slerp(handPalmIn, -n2, 0.50f).normalized;
                Transform tTip = t2.childCount > 0 ? t2.GetChild(0) : null;
                if (tTip != null)
                {
                    ConformPhalanxToMesh(t2, tTip, in2, verts, norms, thighA, thighB, fallbackR, padTip, -10f, 75f, checkMidpoint: true);
                    return (ComputeExactSignedDistToThighMesh(tTip.position, verts, norms, thighA, thighB, fallbackR, out _, out _) - padTip) * 1000f;
                }
                else
                {
                    float estLen = Mathf.Clamp(Vector3.Distance(t1.position, t2.position) * 0.90f, 0.014f, 0.026f);
                    ConformDistalVirtualTipToMesh(t1, t2, estLen, in2, verts, norms, thighA, thighB, fallbackR, padTip, -10f, 75f, out Vector3 tipW);
                    return (ComputeExactSignedDistToThighMesh(tipW, verts, norms, thighA, thighB, fallbackR, out _, out _) - padTip) * 1000f;
                }
            }
            return (ComputeExactSignedDistToThighMesh(t1.position, verts, norms, thighA, thighB, fallbackR, out _, out _) - padProx) * 1000f;
        }

        private static float ConformThumbToThighMesh(
            Animator anim, bool isLeftArm,
            Vector3 handPalmIn,
            Vector3 thighA, Vector3 thighB, Vector3[] verts, Vector3[] norms, float fallbackR, float baseThumbPadM)
        {
            Transform t0 = anim.GetBoneTransform(isLeftArm ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal);
            Transform t1 = anim.GetBoneTransform(isLeftArm ? HumanBodyBones.LeftThumbIntermediate : HumanBodyBones.RightThumbIntermediate);
            Transform t2 = anim.GetBoneTransform(isLeftArm ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal);
            if (t0 == null || t1 == null) return 0f;

            float padProx = baseThumbPadM;
            float padInter = baseThumbPadM * 0.82f;
            float padTip = baseThumbPadM * 0.68f;

            ComputeExactSignedDistToThighMesh(t0.position, verts, norms, thighA, thighB, fallbackR, out _, out Vector3 n0);
            Vector3 in0 = Vector3.Slerp(handPalmIn, -n0, 0.55f).normalized;
            ConformPhalanxToMesh(t0, t1, in0, verts, norms, thighA, thighB, fallbackR, padProx, -24f, 45f, checkMidpoint: true);

            if (t2 != null)
            {
                ComputeExactSignedDistToThighMesh(t1.position, verts, norms, thighA, thighB, fallbackR, out _, out Vector3 n1);
                Vector3 in1 = Vector3.Slerp(handPalmIn, -n1, 0.45f).normalized;
                ConformPhalanxToMesh(t1, t2, in1, verts, norms, thighA, thighB, fallbackR, padInter, -14f, 52f, checkMidpoint: true);

                ComputeExactSignedDistToThighMesh(t2.position, verts, norms, thighA, thighB, fallbackR, out _, out Vector3 n2);
                Vector3 in2 = Vector3.Slerp(handPalmIn, -n2, 0.45f).normalized;
                Transform tTip = t2.childCount > 0 ? t2.GetChild(0) : null;
                if (tTip != null)
                {
                    ConformPhalanxToMesh(t2, tTip, in2, verts, norms, thighA, thighB, fallbackR, padTip, -12f, 52f, checkMidpoint: true);
                    return (ComputeExactSignedDistToThighMesh(tTip.position, verts, norms, thighA, thighB, fallbackR, out _, out _) - padTip) * 1000f;
                }
                else
                {
                    float estLen = Mathf.Clamp(Vector3.Distance(t1.position, t2.position) * 0.90f, 0.015f, 0.026f);
                    ConformDistalVirtualTipToMesh(t1, t2, estLen, in2, verts, norms, thighA, thighB, fallbackR, padTip, -12f, 52f, out Vector3 tipW);
                    return (ComputeExactSignedDistToThighMesh(tipW, verts, norms, thighA, thighB, fallbackR, out _, out _) - padTip) * 1000f;
                }
            }
            return (ComputeExactSignedDistToThighMesh(t1.position, verts, norms, thighA, thighB, fallbackR, out _, out _) - padProx) * 1000f;
        }

        private static void ConformPhalanxToMesh(
            Transform bone, Transform child, Vector3 inDir,
            Vector3[] verts, Vector3[] norms, Vector3 thighA, Vector3 thighB, float fallbackR, float targetPadM,
            float minDeg, float maxDeg, bool checkMidpoint)
        {
            Vector3 segDir = (child.position - bone.position).normalized;
            if (segDir.sqrMagnitude < 1e-5f) return;
            Vector3 curlAxis = Vector3.Cross(segDir, inDir);
            if (curlAxis.sqrMagnitude < 1e-5f) return;
            curlAxis.Normalize();

            if (Vector3.Dot(Quaternion.AngleAxis(15f, curlAxis) * segDir, inDir) <
                Vector3.Dot(Quaternion.AngleAxis(-15f, curlAxis) * segDir, inDir))
            {
                curlAxis = -curlAxis;
            }

            Quaternion baseRot = bone.rotation;
            float bestDeg = 0f;
            float bestCost = float.MaxValue;
            const int steps = 20;
            float EvalCost(float deg)
            {
                bone.rotation = Quaternion.AngleAxis(deg, curlAxis) * baseRot;
                float errEnd = ComputeExactSignedDistToThighMesh(child.position, verts, norms, thighA, thighB, fallbackR, out _, out _) - targetPadM;
                float c = (errEnd < 0f ? (-errEnd * 2.8f) : errEnd) + Mathf.Abs(deg) * 0.00005f;
                if (checkMidpoint)
                {
                    Vector3 mid = Vector3.Lerp(bone.position, child.position, 0.50f);
                    float errMid = ComputeExactSignedDistToThighMesh(mid, verts, norms, thighA, thighB, fallbackR, out _, out _) - (targetPadM * 0.85f);
                    if (errMid < 0f) c += -errMid * 2.2f;
                }
                return c;
            }
            for (int s = 0; s <= steps; s++)
            {
                float deg = Mathf.Lerp(minDeg, maxDeg, (float)s / steps);
                float cost = EvalCost(deg);
                if (cost < bestCost) { bestCost = cost; bestDeg = deg; }
            }
            float lo = Mathf.Max(minDeg, bestDeg - (maxDeg - minDeg) / steps);
            float hi = Mathf.Min(maxDeg, bestDeg + (maxDeg - minDeg) / steps);
            for (int r = 0; r <= 8; r++)
            {
                float deg = Mathf.Lerp(lo, hi, (float)r / 8f);
                float cost = EvalCost(deg);
                if (cost < bestCost) { bestCost = cost; bestDeg = deg; }
            }
            bone.rotation = Quaternion.AngleAxis(bestDeg, curlAxis) * baseRot;
        }

        private static void ConformDistalVirtualTipToMesh(
            Transform parentBone, Transform distalBone, float estLen, Vector3 inDir,
            Vector3[] verts, Vector3[] norms, Vector3 thighA, Vector3 thighB, float fallbackR, float targetPadM,
            float minDeg, float maxDeg, out Vector3 finalTipW)
        {
            Vector3 baseAxisW = (distalBone.position - parentBone.position).normalized;
            Vector3 localTip = distalBone.InverseTransformDirection(baseAxisW) * estLen;
            Vector3 curlAxis = Vector3.Cross(baseAxisW, inDir);
            if (curlAxis.sqrMagnitude < 1e-5f)
            {
                finalTipW = distalBone.position + baseAxisW * estLen;
                return;
            }
            curlAxis.Normalize();
            if (Vector3.Dot(Quaternion.AngleAxis(15f, curlAxis) * baseAxisW, inDir) <
                Vector3.Dot(Quaternion.AngleAxis(-15f, curlAxis) * baseAxisW, inDir))
            {
                curlAxis = -curlAxis;
            }

            Quaternion baseRot = distalBone.rotation;
            float bestDeg = 0f;
            float bestCost = float.MaxValue;
            finalTipW = distalBone.position + baseAxisW * estLen;
            for (int s = 0; s <= 20; s++)
            {
                float deg = Mathf.Lerp(minDeg, maxDeg, (float)s / 20f);
                distalBone.rotation = Quaternion.AngleAxis(deg, curlAxis) * baseRot;
                Vector3 tipW = distalBone.TransformPoint(localTip);
                float err = ComputeExactSignedDistToThighMesh(tipW, verts, norms, thighA, thighB, fallbackR, out _, out _) - targetPadM;
                float cost = (err < 0f ? (-err * 2.8f) : err) + Mathf.Abs(deg) * 0.00004f;
                if (cost < bestCost) { bestCost = cost; bestDeg = deg; finalTipW = tipW; }
            }
            distalBone.rotation = Quaternion.AngleAxis(bestDeg, curlAxis) * baseRot;
            finalTipW = distalBone.TransformPoint(localTip);
        }

        private static float MeasureThighSurfaceRadius(
            Vector3 thighA, Vector3 thighB, Vector3 axisPoint, Vector3 radialOutDir,
            Vector3[] thighVerts, float fallbackRadius)
        {
            if (thighVerts == null || thighVerts.Length == 0) return fallbackRadius;
            Vector3 thighDir = (thighB - thighA).normalized;
            float maxProj = 0f;
            int hits = 0;
            for (int i = 0; i < thighVerts.Length; i++)
            {
                Vector3 rel = thighVerts[i] - axisPoint;
                float along = Vector3.Dot(rel, thighDir);
                if (Mathf.Abs(along) > 0.030f) continue;
                Vector3 radVec = rel - thighDir * along;
                float rLen = radVec.magnitude;
                if (rLen < 0.02f || rLen > 0.108f) continue;
                if (Vector3.Dot(radVec / rLen, radialOutDir) > 0.85f)
                {
                    hits++;
                    if (rLen > maxProj) maxProj = rLen;
                }
            }
            return (hits >= 3 && maxProj > 0.03f) ? maxProj : fallbackRadius;
        }

        /// <summary>
        /// Signed distance (meters) from a world point p to the partner's baked thigh skin surface
        /// (positive = outside skin, negative = inside thigh).
        /// </summary>
        private static float ComputeSignedDistToThighSurface(
            Vector3 p, Vector3 thighA, Vector3 thighB, Vector3[] thighVerts, float fallbackRadius)
        {
            Vector3 seg = thighB - thighA;
            float lenSq = Mathf.Max(1e-6f, seg.sqrMagnitude);
            float tSeg = Mathf.Clamp01(Vector3.Dot(p - thighA, seg) / lenSq);
            Vector3 onAxis = thighA + seg * tSeg;
            Vector3 rad = p - onAxis;
            float distFromAxis = rad.magnitude;
            if (distFromAxis < 1e-5f) return -fallbackRadius;
            float rSkin = MeasureThighSurfaceRadius(thighA, thighB, onAxis, rad / distFromAxis, thighVerts, fallbackRadius);
            return distFromAxis - rSkin;
        }

        private static Vector3 LocalInwardToThighAxis(Vector3 p, Vector3 thighA, Vector3 thighB, Vector3 fallbackInDir)
        {
            Vector3 seg = thighB - thighA;
            float tSeg = Mathf.Clamp01(Vector3.Dot(p - thighA, seg) / Mathf.Max(1e-6f, seg.sqrMagnitude));
            Vector3 toAxis = (thighA + seg * tSeg) - p;
            return toAxis.sqrMagnitude > 1e-6f ? toAxis.normalized : fallbackInDir;
        }

        private static float ConformFingerToThighSurface(
            Animator anim,
            HumanBodyBones bProx,
            HumanBodyBones bInter,
            HumanBodyBones bDist,
            Vector3 palmInDir,
            Vector3 thighA, Vector3 thighB, Vector3[] thighVerts, float fallbackR, float targetPadM)
        {
            Transform t0 = anim.GetBoneTransform(bProx);
            Transform t1 = anim.GetBoneTransform(bInter);
            Transform t2 = anim.GetBoneTransform(bDist);
            if (t0 == null || t1 == null) return 0f;

            ConformPhalanxToSurface(t0, t1, LocalInwardToThighAxis(t0.position, thighA, thighB, palmInDir), thighA, thighB, thighVerts, fallbackR, targetPadM, -75f, 75f);
            if (t2 != null)
            {
                ConformPhalanxToSurface(t1, t2, LocalInwardToThighAxis(t1.position, thighA, thighB, palmInDir), thighA, thighB, thighVerts, fallbackR, targetPadM, -65f, 80f);
                Transform tTip = t2.childCount > 0 ? t2.GetChild(0) : null;
                if (tTip != null)
                {
                    ConformPhalanxToSurface(t2, tTip, LocalInwardToThighAxis(t2.position, thighA, thighB, palmInDir), thighA, thighB, thighVerts, fallbackR, targetPadM, -55f, 75f);
                    return (ComputeSignedDistToThighSurface(tTip.position, thighA, thighB, thighVerts, fallbackR) - targetPadM) * 1000f;
                }
                else
                {
                    // Estimate tip ~1.8cm past distal joint along current distal direction
                    float estLen = Mathf.Clamp(Vector3.Distance(t1.position, t2.position) * 0.78f, 0.012f, 0.025f);
                    ConformDistalVirtualTipToSurface(t1, t2, estLen, LocalInwardToThighAxis(t2.position, thighA, thighB, palmInDir), thighA, thighB, thighVerts, fallbackR, targetPadM, -55f, 70f, out Vector3 tipW);
                    return (ComputeSignedDistToThighSurface(tipW, thighA, thighB, thighVerts, fallbackR) - targetPadM) * 1000f;
                }
            }
            return (ComputeSignedDistToThighSurface(t1.position, thighA, thighB, thighVerts, fallbackR) - targetPadM) * 1000f;
        }

        private static float ConformThumbToThighSurface(
            Animator anim, bool isLeftArm,
            Vector3 palmInDir,
            Vector3 thighA, Vector3 thighB, Vector3[] thighVerts, float fallbackR, float targetPadM)
        {
            Transform t0 = anim.GetBoneTransform(isLeftArm ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal);
            Transform t1 = anim.GetBoneTransform(isLeftArm ? HumanBodyBones.LeftThumbIntermediate : HumanBodyBones.RightThumbIntermediate);
            Transform t2 = anim.GetBoneTransform(isLeftArm ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal);
            if (t0 == null || t1 == null) return 0f;

            // Anatomical thumb flexion toward palmInDir with natural human CMC/MCP/IP joint limits
            // (prevents backwards hyper-extension or lateral dislocation around the curved thigh)
            Vector3 seg = thighB - thighA;
            float tSeg = Mathf.Clamp01(Vector3.Dot(t0.position - thighA, seg) / Mathf.Max(1e-6f, seg.sqrMagnitude));
            Vector3 toThighAxis = ((thighA + seg * tSeg) - t0.position).normalized;
            Vector3 cmcInDir = Vector3.Slerp(palmInDir, toThighAxis, 0.25f).normalized;
            Vector3 jointInDir = palmInDir.sqrMagnitude > 1e-5f ? palmInDir.normalized : cmcInDir;

            ConformPhalanxToSurface(t0, t1, cmcInDir, thighA, thighB, thighVerts, fallbackR, targetPadM, -24f, 22f);
            if (t2 != null)
            {
                ConformPhalanxToSurface(t1, t2, jointInDir, thighA, thighB, thighVerts, fallbackR, targetPadM, -10f, 22f);
                Transform tTip = t2.childCount > 0 ? t2.GetChild(0) : null;
                if (tTip != null)
                {
                    ConformPhalanxToSurface(t2, tTip, jointInDir, thighA, thighB, thighVerts, fallbackR, targetPadM, -8f, 20f);
                    return (ComputeSignedDistToThighSurface(tTip.position, thighA, thighB, thighVerts, fallbackR) - targetPadM) * 1000f;
                }
                else
                {
                    float estLen = Mathf.Clamp(Vector3.Distance(t1.position, t2.position) * 0.80f, 0.014f, 0.026f);
                    ConformDistalVirtualTipToSurface(t1, t2, estLen, jointInDir, thighA, thighB, thighVerts, fallbackR, targetPadM, -8f, 20f, out Vector3 tipW);
                    return (ComputeSignedDistToThighSurface(tipW, thighA, thighB, thighVerts, fallbackR) - targetPadM) * 1000f;
                }
            }
            return (ComputeSignedDistToThighSurface(t1.position, thighA, thighB, thighVerts, fallbackR) - targetPadM) * 1000f;
        }

        private static void ConformPhalanxToSurface(
            Transform bone, Transform child, Vector3 inDir,
            Vector3 thighA, Vector3 thighB, Vector3[] thighVerts, float fallbackR, float targetPadM,
            float minDeg, float maxDeg)
        {
            Vector3 segDir = (child.position - bone.position).normalized;
            if (segDir.sqrMagnitude < 1e-5f) return;
            Vector3 curlAxis = Vector3.Cross(segDir, inDir);
            if (curlAxis.sqrMagnitude < 1e-5f) return;
            curlAxis.Normalize();

            // Orient curlAxis so +deg bends child toward inDir (toward thigh surface)
            if (Vector3.Dot(Quaternion.AngleAxis(15f, curlAxis) * segDir, inDir) <
                Vector3.Dot(Quaternion.AngleAxis(-15f, curlAxis) * segDir, inDir))
            {
                curlAxis = -curlAxis;
            }

            Quaternion baseRot = bone.rotation;
            float bestDeg = 0f;
            float bestAbsErr = float.MaxValue;
            const int steps = 16;
            for (int s = 0; s <= steps; s++)
            {
                float deg = Mathf.Lerp(minDeg, maxDeg, (float)s / steps);
                bone.rotation = Quaternion.AngleAxis(deg, curlAxis) * baseRot;
                float err = ComputeSignedDistToThighSurface(child.position, thighA, thighB, thighVerts, fallbackR) - targetPadM;
                // Slightly prefer non-penetrating (+err) over penetrating (-err) and mild natural curl
                float cost = (err < 0f ? (-err * 2.5f) : err) + Mathf.Abs(deg) * 0.00010f;
                if (cost < bestAbsErr) { bestAbsErr = cost; bestDeg = deg; }
            }
            // Refine around bestDeg
            float lo = Mathf.Max(minDeg, bestDeg - (maxDeg - minDeg) / steps);
            float hi = Mathf.Min(maxDeg, bestDeg + (maxDeg - minDeg) / steps);
            for (int r = 0; r <= 8; r++)
            {
                float deg = Mathf.Lerp(lo, hi, (float)r / 8f);
                bone.rotation = Quaternion.AngleAxis(deg, curlAxis) * baseRot;
                float err = ComputeSignedDistToThighSurface(child.position, thighA, thighB, thighVerts, fallbackR) - targetPadM;
                float cost = (err < 0f ? (-err * 2.5f) : err) + Mathf.Abs(deg) * 0.00010f;
                if (cost < bestAbsErr) { bestAbsErr = cost; bestDeg = deg; }
            }
            bone.rotation = Quaternion.AngleAxis(bestDeg, curlAxis) * baseRot;
        }

        private static void ConformDistalVirtualTipToSurface(
            Transform parentBone, Transform distalBone, float estLen, Vector3 inDir,
            Vector3 thighA, Vector3 thighB, Vector3[] thighVerts, float fallbackR, float targetPadM,
            float minDeg, float maxDeg, out Vector3 finalTipW)
        {
            Vector3 baseAxisW = (distalBone.position - parentBone.position).normalized;
            Vector3 localTip = distalBone.InverseTransformDirection(baseAxisW) * estLen;
            Vector3 curlAxis = Vector3.Cross(baseAxisW, inDir);
            if (curlAxis.sqrMagnitude < 1e-5f)
            {
                finalTipW = distalBone.position + baseAxisW * estLen;
                return;
            }
            curlAxis.Normalize();
            if (Vector3.Dot(Quaternion.AngleAxis(15f, curlAxis) * baseAxisW, inDir) <
                Vector3.Dot(Quaternion.AngleAxis(-15f, curlAxis) * baseAxisW, inDir))
            {
                curlAxis = -curlAxis;
            }

            Quaternion baseRot = distalBone.rotation;
            float bestDeg = 0f;
            float bestCost = float.MaxValue;
            finalTipW = distalBone.position + baseAxisW * estLen;
            for (int s = 0; s <= 16; s++)
            {
                float deg = Mathf.Lerp(minDeg, maxDeg, (float)s / 16f);
                distalBone.rotation = Quaternion.AngleAxis(deg, curlAxis) * baseRot;
                Vector3 tipW = distalBone.TransformPoint(localTip);
                float err = ComputeSignedDistToThighSurface(tipW, thighA, thighB, thighVerts, fallbackR) - targetPadM;
                float cost = err < 0f ? (-err * 2.5f) : err;
                if (cost < bestCost) { bestCost = cost; bestDeg = deg; finalTipW = tipW; }
            }
            distalBone.rotation = Quaternion.AngleAxis(bestDeg, curlAxis) * baseRot;
            finalTipW = distalBone.TransformPoint(localTip);
        }

        /// <summary>
        /// Measures the partner's live top skin surface Y directly underneath Milltina's left and right breast mounds
        /// (pelvis / lower abdomen / groin surface, excluding raised outer knees/shins) so SoftBodyBreastController
        /// and GPZ_Squish keep the breasts riding smoothly on top of the moving waist with 0mm penetration.
        /// </summary>
        public float MeasurePelvisTopSurfaceYUnderBreasts(
            Vector3 breastMoundLWorld,
            Vector3 breastMoundRWorld,
            out float topYL,
            out float topYR,
            float footprintHalfX = 0.038f,
            float footprintHalfZ = 0.036f)
        {
            topYL = float.NegativeInfinity;
            topYR = float.NegativeInfinity;
            if (!IsInitialized || PartnerRenderers == null || PartnerRenderers.Length == 0)
            {
                float fb = _hips != null ? (_hips.position.y + 0.08f) : 0.28f;
                topYL = fb;
                topYR = fb;
                return fb;
            }

            if (_runtimeSurfaceBakeMesh == null) _runtimeSurfaceBakeMesh = new Mesh();
            float midX = _hips != null ? _hips.position.x : 0f;
            float invSigX2 = 0.5f / Mathf.Max(1e-4f, footprintHalfX * footprintHalfX);
            float invSigZ2 = 0.5f / Mathf.Max(1e-4f, footprintHalfZ * footprintHalfZ);
            float cutX = footprintHalfX * 2.6f;
            float cutZ = footprintHalfZ * 2.6f;

            // Smooth C-infinity Gaussian-weighted upper-surface estimator (zero discrete box-entry steps or percentile jumps!)
            float wSumL = 0f, wySumL = 0f, wy2SumL = 0f;
            float wSumR = 0f, wySumR = 0f, wy2SumR = 0f;

            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                var smr = PartnerRenderers[ri];
                if (smr == null || smr.sharedMesh == null) continue;
                var verts = BakeWorldVerts(smr, _runtimeSurfaceBakeMesh);
                for (int vi = 0; vi < verts.Length; vi++)
                {
                    Vector3 v = verts[vi];
                    float absX = Mathf.Abs(v.x - midX);
                    // Smooth taper at midline (0.015..0.028m) and outer waist (0.085..0.110m) so no vertex ever pops in/out
                    if (absX <= 0.015f || absX >= 0.110f) continue;
                    float xMask = Mathf.SmoothStep(0f, 1f, (absX - 0.015f) / 0.013f) *
                                  Mathf.SmoothStep(0f, 1f, (0.110f - absX) / 0.025f);
                    if (xMask <= 1e-4f) continue;

                    float dxL = v.x - breastMoundLWorld.x;
                    float dzL = v.z - breastMoundLWorld.z;
                    if (Mathf.Abs(dxL) < cutX && Mathf.Abs(dzL) < cutZ)
                    {
                        float w = xMask * Mathf.Exp(-(dxL * dxL * invSigX2 + dzL * dzL * invSigZ2));
                        if (w > 1e-4f)
                        {
                            wSumL += w;
                            wySumL += w * v.y;
                            wy2SumL += w * v.y * v.y;
                        }
                    }

                    float dxR = v.x - breastMoundRWorld.x;
                    float dzR = v.z - breastMoundRWorld.z;
                    if (Mathf.Abs(dxR) < cutX && Mathf.Abs(dzR) < cutZ)
                    {
                        float w = xMask * Mathf.Exp(-(dxR * dxR * invSigX2 + dzR * dzR * invSigZ2));
                        if (w > 1e-4f)
                        {
                            wSumR += w;
                            wySumR += w * v.y;
                            wy2SumR += w * v.y * v.y;
                        }
                    }
                }
            }

            float fallbackY = _hips != null ? (_hips.position.y + 0.070f) : 0.28f;
            topYL = EvalSmoothUpperSurface(wSumL, wySumL, wy2SumL, fallbackY);
            topYR = EvalSmoothUpperSurface(wSumR, wySumR, wy2SumR, fallbackY);
            return 0.5f * (topYL + topYR);
        }

        /// <summary>
        /// Directly measures the true upper skin Y of the partner's TORSO/PELVIS ONLY (strictly excluding thighs/knees/arms)
        /// within the breast footprint [centerW.x +- halfX, centerW.z +- halfZ], so PlusXL rests directly on the partner's
        /// actual abdomen/pelvis surface without any phantom floating wall.
        /// </summary>
        public float MeasurePartnerTorsoTopYUnderArea(Vector3 centerW, float halfX = 0.095f, float halfZ = 0.065f)
        {
            if (!IsInitialized || PartnerRenderers == null || PartnerRenderers.Length == 0 || PartnerAnimator == null)
                return _hips != null ? (_hips.position.y + 0.065f) : 0.275f;

            if (_runtimeSurfaceBakeMesh == null) _runtimeSurfaceBakeMesh = new Mesh { hideFlags = HideFlags.HideAndDontSave };
            var torsoSet = new System.Collections.Generic.HashSet<Transform>();
            if (_hips != null) torsoSet.Add(_hips);
            if (_spine != null) torsoSet.Add(_spine);
            if (_chest != null) torsoSet.Add(_chest);
            if (_upperChest != null) torsoSet.Add(_upperChest);

            float maxY = float.NegativeInfinity;
            int hits = 0;
            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                var smr = PartnerRenderers[ri];
                if (smr == null || smr.sharedMesh == null) continue;
                var bones = smr.bones;
                var bIdxSet = new System.Collections.Generic.HashSet<int>();
                for (int bi = 0; bi < bones.Length; bi++)
                    if (bones[bi] != null && torsoSet.Contains(bones[bi])) bIdxSet.Add(bi);
                if (bIdxSet.Count == 0) continue;

                var bws = smr.sharedMesh.boneWeights;
                var verts = BakeWorldVerts(smr, _runtimeSurfaceBakeMesh);
                for (int vi = 0; vi < verts.Length && vi < bws.Length; vi++)
                {
                    var bw = bws[vi];
                    float wT = (bIdxSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bIdxSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                             + (bIdxSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bIdxSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (wT < 0.45f) continue;
                    Vector3 v = verts[vi];
                    if (Mathf.Abs(v.x - centerW.x) <= halfX && Mathf.Abs(v.z - centerW.z) <= halfZ && v.y > 0.10f)
                    {
                        if (v.y > maxY) maxY = v.y;
                        hits++;
                    }
                }
            }
            return (hits >= 3 && maxY > 0.12f) ? maxY : (_hips != null ? (_hips.position.y + 0.065f) : 0.275f);
        }

        private static float EvalSmoothUpperSurface(float wSum, float wySum, float wy2Sum, float fallback)
        {
            if (wSum <= 1e-4f) return fallback;
            float mean = wySum / wSum;
            float var = Mathf.Max(0f, (wy2Sum / wSum) - mean * mean);
            // mean + 1.35 * std smoothly tracks the true upper skin surface (~91st percentile) with C-infinity continuity
            return mean + 1.35f * Mathf.Sqrt(var);
        }

        private Mesh _runtimeSurfaceBakeMesh;

        public void Dispose()
        {
            if (_runtimeSurfaceBakeMesh != null)
            {
                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(_runtimeSurfaceBakeMesh);
                else
                    UnityEngine.Object.DestroyImmediate(_runtimeSurfaceBakeMesh);
                _runtimeSurfaceBakeMesh = null;
            }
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

        private static void BakeWorldVertsAndNormals(SkinnedMeshRenderer smr, Mesh tmpBake, out Vector3[] vertsW, out Vector3[] normsW)
        {
            smr.BakeMesh(tmpBake, true);
            vertsW = tmpBake.vertices;
            normsW = tmpBake.normals;
            var mat = smr.transform.localToWorldMatrix;
            var nMat = mat.inverse.transpose;
            if (normsW == null || normsW.Length != vertsW.Length)
            {
                normsW = new Vector3[vertsW.Length];
                for (int i = 0; i < vertsW.Length; i++) normsW[i] = Vector3.up;
            }
            for (int i = 0; i < vertsW.Length; i++)
            {
                vertsW[i] = mat.MultiplyPoint3x4(vertsW[i]);
                Vector3 n = nMat.MultiplyVector(normsW[i]);
                normsW[i] = n.sqrMagnitude > 1e-8f ? n.normalized : Vector3.up;
            }
        }
    }
}
