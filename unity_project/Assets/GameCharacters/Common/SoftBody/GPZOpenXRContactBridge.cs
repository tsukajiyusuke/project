using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Cleavage socket mode matching GPZ official Normal vs Vertical socket definitions:
    ///   - Vertical: Entrance at front cleavage apex (+Z forward -> insertion axis -Z into sternum; Motions 1 & 2)
    ///   - Normal:   Entrance at bottom cleavage (-Y tilted 9.2 deg -> insertion axis +Y upward through cleavage; Motions 3 & 4)
    /// </summary>
    public enum CleavageSocketMode
    {
        None = 0,
        Vertical = 1,
        Normal = 2
    }

    /// <summary>
    /// Commercial OpenXR C# runtime bridge for GPZ/lilToon shaders (ZERO VRChat SDK dependency!).
    /// Feeds live world-space contact transforms, palm-plane squish frames, AND cleavage socket/plug
    /// insertion dent + rod shadow directly into GPZ's MaterialPropertyBlock every frame:
    ///
    ///   1. GPZ_Squish (Left palm -> SqC ray, Right palm -> SqH ray):
    ///      0mm flush underside flattening + outward/upward flesh bulge ("肉盛り").
    ///   2. GPZ_Touch (8 finger pads + up to 8 OpenXR VR player hands):
    ///      Tight finger dimples ("もっちり凹み") + fragment pixel-normal recalculation.
    ///   3. GPZ_Dent + GPZ_RodShadow (Cleavage Socket vs World-Fixed Plug):
    ///      Chest-attached Vertical (Motions 1&2) or Normal (Motions 3&4) socket moves with the character's
    ///      motion against a world-fixed plug (placed at the shallowest insertion state), driving real-time
    ///      cleavage indentation (_GPZ_Origin/_GPZ_Axis/_GPZ_TipN) & cast/contact rod shadows (_GPZ_Rod*)!
    /// </summary>
    [DefaultExecutionOrder(12600)]
    public class GPZOpenXRContactBridge : MonoBehaviour
    {
        [Header("References")]
        public SkinnedMeshRenderer bodySkinnedMesh;
        public Animator animator;
        public SoftBodyBreastController softBody;
        public SelfHandBreastRigController handRig;

        [Header("GPZ Cleavage Socket & World-Fixed Plug (GPZ_Dent + GPZ_RodShadow)")]
        public bool enableCleavageDent = true;
        public CleavageSocketMode activeSocketMode = CleavageSocketMode.None;
        [Tooltip("Optional world-fixed plug root Transform (origin = base, +Z = tip direction). Tip = plugTransform.TransformPoint(0, 0, plugLengthMeters).")]
        public Transform worldPlugTransform;
        [Tooltip("Total plug length (meters) along plugTransform +Z from base to tip (unified across all sockets & plugs).")]
        [Range(0.06f, 0.35f)] public float plugLengthMeters = 0.135f;
        [Tooltip("Plug capsule radius (meters).")]
        [Range(0.008f, 0.040f)] public float plugRadiusMeters = 0.017f;
        [Tooltip("If false (default), plug stays 100% world-fixed (exact VR stationary-player behavior). If true, base stays fixed while axis gently tilts toward socket.")]
        public bool enableSoftPlugTilt = false;

        [Header("GPZ_Dent Parameters (Unified Cleavage Socket Length)")]
        [Range(0.05f, 0.35f)] public float dentReachMeters = 0.135f;
        [Range(0.05f, 0.35f)] public float dentSegmentMeters = 0.135f;
        [Range(0.010f, 0.12f)] public float verticalDentRadiusMeters = 0.048f;
        [Range(0.005f, 0.05f)] public float verticalDentDepthMeters = 0.022f;
        [Range(0.010f, 0.12f)] public float normalDentRadiusMeters = 0.042f;
        [Range(0.005f, 0.05f)] public float normalDentDepthMeters = 0.022f;
        [Range(0.0f, 0.06f)] public float dentFadeInMeters = 0.018f;
        [Range(0.5f, 3.0f)] public float dentShape = 1.5f;
        [Range(0.0f, 1.0f)] public float dentInside = 0.65f;
        [Range(-0.02f, 0.02f)] public float dentSinkMeters = 0.004f;

        [Header("GPZ_RodShadow Parameters (Insertion-Synchronized Cleavage Shadow)")]
        public bool enableRodShadow = true;
        [Range(0f, 1f)] public float rodCastIntensity = 0.32f;
        [Range(0f, 1f)] public float rodContactAO = 0.40f;
        [Range(0.005f, 0.05f)] public float rodRadiusMeters = 0.017f;
        [Range(0.002f, 0.04f)] public float rodSoftnessMeters = 0.014f;
        [Range(0.05f, 0.35f)] public float rodLengthMeters = 0.135f;
        [Range(0.05f, 0.40f)] public float rodReachMeters = 0.165f;

        [Header("GPZ_Touch (Finger-Only Tight Soft Indentation + Pixel Normal)")]
        public bool enableTouchDent = true;
        [Range(0f, 0.035f)] public float touchDepthMeters = 0.0045f;
        [Range(0.010f, 0.10f)] public float touchRadiusMeters = 0.024f;
        [Range(0.001f, 0.012f)] public float touchNormalEpsMeters = 0.0035f;
        [Range(0.20f, 0.80f)] public float touchRangeMeters = 0.48f;
        [Tooltip("Inward embed offset along inner palm normal for finger pads (meters). Kept subtle so fingers stay 0mm flush.")]
        [Range(-0.01f, 0.020f)] public float fingerTouchEmbedMeters = 0.001f;

        [Header("GPZ_Squish (Flush 0mm Palm Flattening + Flesh Bulge Spread '肉盛り', No Broad Blotch Shade)")]
        public bool enablePalmSquishBulge = true;
        [Range(0f, 1f)] public float squishStrength = 0.92f;
        [Range(0.004f, 0.045f)] public float squishMaxMeters = 0.012f;
        [Range(0.004f, 0.045f)] public float squishFalloffMeters = 0.014f;
        [Tooltip("Outward/upward tangential flesh bulge ratio (肉盛り) per meter of underside flattening!")]
        [Range(0f, 1.0f)] public float squishSpreadBulge = 0.72f;
        [Tooltip("Extra inward press past inner palm skin (0.000m = stops EXACTLY flush at 0mm on palm surface, zero air gap!).")]
        [Range(-0.005f, 0.020f)] public float palmSquishPressMeters = 0.000f;
        [Range(0.025f, 0.12f)] public float basePlateRadiusMeters = 0.052f;
        [Tooltip("Disabled (0) so broad flat-plate shadow never spills onto un-dented skin; contour shadows use GPZ_SSAO + GPZ_ContactShadow.")]
        [Range(0f, 0.08f)] public float squishShadeDepthMeters = 0.0f;
        public Color squishShadeColor = new Color(0.76f, 0.54f, 0.52f, 0.0f);

        [Header("GPZ Arm-Cradle / Forearm Hug Mode (Bounded Underside Indentation + Clean Flesh Bulge '肉盛り', No Hand-Grab Dimples)")]
        public bool enableArmHugTouchDimples = false;
        [Range(0f, 0.020f)] public float armTouchDepthMeters = 0.000f;
        [Range(0.012f, 0.05f)] public float armTouchRadiusMeters = 0.024f;
        [Range(0.030f, 0.10f)] public float armPlateRadiusMeters = 0.052f;
        [Range(0.005f, 0.040f)] public float armSquishMaxMeters = 0.032f;
        [Range(0.005f, 0.030f)] public float armSquishFalloffMeters = 0.018f;
        [Range(0f, 1.0f)] public float armSquishSpreadBulge = 0.50f;
        [Range(-0.005f, 0.010f)] public float armSquishPressMeters = 0.000f;
        [Tooltip("Tighter plug-hugging GPZ_Dent radius/depth in ForearmCradleHug mode so GPZ_Dent wraps the 17mm plug without prying the front cleavage seam apart in front of the plug.")]
        [Range(0.014f, 0.045f)] public float armNormalDentRadiusMeters = 0.028f;
        [Range(0.004f, 0.030f)] public float armNormalDentDepthMeters = 0.016f;

        /// <summary>Safe effective GPZ_Squish max ceiling in Arm-Hug mode (>= 32mm so crater cutoff smoothstep never triggers even at peak bounce).</summary>
        public float EffectiveArmSquishMaxMeters => Mathf.Max(armSquishMaxMeters, 0.032f);

        // Diagnostics (readable by verification tools)
        public int LastActiveSelfTouchCount { get; private set; }
        public int LastActiveOtherTouchCount { get; private set; }
        public float LastSquishDistL { get; private set; }
        public float LastSquishDistR { get; private set; }
        public float LastDentDepthMeters { get; private set; }
        public float LastDentTipN { get; private set; }
        public bool LastDentActive { get; private set; }
        public bool IsUsingGPZShader { get; private set; }
        public float CalibratedCleavageHeightMeters { get; private set; } = 0.11f;
        public float CalibratedCleavageDepthMeters { get; private set; } = 0.055f;
        public Vector3 CalibratedVerticalSocketChest => _verticalSocketLocalPosChest;
        public Vector3 CalibratedNormalSocketChest => _normalSocketLocalPosChest;

        // Calibrated socket local offsets on Chest bone (computed from actual Cow0/Cow100/PlusXL mesh!)
        private bool _socketsCalibrated;
        private Vector3 _normalSocketLocalPosChest;
        private Quaternion _normalSocketLocalRotChest = Quaternion.identity;
        private Vector3 _verticalSocketLocalPosChest;
        private Quaternion _verticalSocketLocalRotChest = Quaternion.identity;

        // Shader property IDs (matched verbatim to GPZ custom.hlsl)
        private static readonly int IdTouchSelfMat = Shader.PropertyToID("_VRChatContact_Transforms_GPZ_TouchSelf");
        private static readonly int IdTouchSelfDat = Shader.PropertyToID("_VRChatContact_Data_GPZ_TouchSelf");
        private static readonly int IdTouchOtherMat = Shader.PropertyToID("_VRChatContact_Transforms_GPZ_Touch");
        private static readonly int IdTouchOtherDat = Shader.PropertyToID("_VRChatContact_Data_GPZ_Touch");
        private static readonly int IdSqCMat = Shader.PropertyToID("_VRChatContact_Transforms_GPZ_SqC");
        private static readonly int IdSqCDat = Shader.PropertyToID("_VRChatContact_Data_GPZ_SqC");
        private static readonly int IdSqHMat = Shader.PropertyToID("_VRChatContact_Transforms_GPZ_SqH");
        private static readonly int IdSqHDat = Shader.PropertyToID("_VRChatContact_Data_GPZ_SqH");

        private static readonly int IdAvatarScale = Shader.PropertyToID("_GPZ_AvatarScale");
        private static readonly int IdBaseScale = Shader.PropertyToID("_GPZ_BaseScale");
        private static readonly int IdSizeScale = Shader.PropertyToID("_GPZ_SizeScale");

        private static readonly int IdDentEnable = Shader.PropertyToID("_GPZ_DentEnable");
        private static readonly int IdDentOn = Shader.PropertyToID("_GPZ_DentOn");
        private static readonly int IdTipN = Shader.PropertyToID("_GPZ_TipN");
        private static readonly int IdReach = Shader.PropertyToID("_GPZ_Reach");
        private static readonly int IdOrigin = Shader.PropertyToID("_GPZ_Origin");
        private static readonly int IdAxis = Shader.PropertyToID("_GPZ_Axis");
        private static readonly int IdSegment = Shader.PropertyToID("_GPZ_Segment");
        private static readonly int IdDentRadius = Shader.PropertyToID("_GPZ_DentRadius");
        private static readonly int IdDentDepth = Shader.PropertyToID("_GPZ_DentDepth");
        private static readonly int IdDentShape = Shader.PropertyToID("_GPZ_DentShape");
        private static readonly int IdDentInside = Shader.PropertyToID("_GPZ_DentInside");
        private static readonly int IdDentSink = Shader.PropertyToID("_GPZ_DentSink");
        private static readonly int IdDentNormal = Shader.PropertyToID("_GPZ_DentNormal");
        private static readonly int IdDentNormalEps = Shader.PropertyToID("_GPZ_DentNormalEps");
        private static readonly int IdDentFadeIn = Shader.PropertyToID("_GPZ_DentFadeIn");

        private static readonly int IdRodEnable = Shader.PropertyToID("_GPZ_RodEnable");
        private static readonly int IdRodIntensity = Shader.PropertyToID("_GPZ_RodIntensity");
        private static readonly int IdRodAO = Shader.PropertyToID("_GPZ_RodAO");
        private static readonly int IdRodRadius = Shader.PropertyToID("_GPZ_RodRadius");
        private static readonly int IdRodSoft = Shader.PropertyToID("_GPZ_RodSoft");
        private static readonly int IdRodLength = Shader.PropertyToID("_GPZ_RodLength");
        private static readonly int IdRodReach = Shader.PropertyToID("_GPZ_RodReach");

        private static readonly int IdTouchEnable = Shader.PropertyToID("_GPZ_TouchEnable");
        private static readonly int IdTouchDepth = Shader.PropertyToID("_GPZ_TouchDepth");
        private static readonly int IdTouchRadius = Shader.PropertyToID("_GPZ_TouchRadius");
        private static readonly int IdTouchNormalEps = Shader.PropertyToID("_GPZ_TouchNormalEps");
        private static readonly int IdTouchRange = Shader.PropertyToID("_GPZ_TouchRange");

        private static readonly int IdSquishEnable = Shader.PropertyToID("_GPZ_SquishEnable");
        private static readonly int IdSquishUnit = Shader.PropertyToID("_GPZ_SquishUnit");
        private static readonly int IdSquishStrength = Shader.PropertyToID("_GPZ_SquishStrength");
        private static readonly int IdSquishMax = Shader.PropertyToID("_GPZ_SquishMax");
        private static readonly int IdSquishFalloff = Shader.PropertyToID("_GPZ_SquishFalloff");
        private static readonly int IdSquishSpread = Shader.PropertyToID("_GPZ_SquishSpread");
        private static readonly int IdSquishBias = Shader.PropertyToID("_GPZ_SquishBias");
        private static readonly int IdSquishLayer = Shader.PropertyToID("_GPZ_SquishLayer");
        private static readonly int IdSquishShade = Shader.PropertyToID("_GPZ_SquishShade");
        private static readonly int IdSquishMode = Shader.PropertyToID("_GPZ_SquishMode");
        private static readonly int IdSquishShadeColor = Shader.PropertyToID("_GPZ_SquishShadeColor");
        private static readonly int IdSquishDist = Shader.PropertyToID("_GPZ_SquishDist");
        private static readonly int IdSquishDistB = Shader.PropertyToID("_GPZ_SquishDistB");
        private static readonly int IdSquishDistD = Shader.PropertyToID("_GPZ_SquishDistD");
        private static readonly int IdSquishRay = Shader.PropertyToID("_GPZ_SquishRay");
        private static readonly int IdSquishRayB = Shader.PropertyToID("_GPZ_SquishRayB");
        private static readonly int IdSquishRayD = Shader.PropertyToID("_GPZ_SquishRayD");
        private static readonly int IdSquishLocal = Shader.PropertyToID("_GPZ_SquishLocal");
        private static readonly int IdSquishLocalB = Shader.PropertyToID("_GPZ_SquishLocalB");
        private static readonly int IdSquishLocalD = Shader.PropertyToID("_GPZ_SquishLocalD");

        private MaterialPropertyBlock _mpb;
        private readonly Matrix4x4[] _touchSelfMats = new Matrix4x4[9];
        private readonly Vector4[] _touchSelfData = new Vector4[9];
        private readonly Matrix4x4[] _touchOtherMats = new Matrix4x4[9];
        private readonly Vector4[] _touchOtherData = new Vector4[9];
        private readonly Matrix4x4[] _sqCMats = new Matrix4x4[9];
        private readonly Vector4[] _sqCData = new Vector4[9];
        private readonly Matrix4x4[] _sqHMats = new Matrix4x4[9];
        private readonly Vector4[] _sqHData = new Vector4[9];

        private Transform _lIdxInter, _lMidInter, _lRngInter, _lLitInter;
        private Transform _rIdxInter, _rMidInter, _rRngInter, _rLitInter;
        private bool _bonesCached;

        private void Awake()
        {
            CacheReferences();
            CalibrateCleavageSockets();
        }

        public void CacheReferences()
        {
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            if (softBody == null) softBody = GetComponentInChildren<SoftBodyBreastController>(true);
            if (handRig == null) handRig = GetComponent<SelfHandBreastRigController>() ?? GetComponentInChildren<SelfHandBreastRigController>(true);
            if (bodySkinnedMesh == null)
            {
                foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    if (smr != null && string.Equals(smr.name, "Milltina_body", StringComparison.OrdinalIgnoreCase))
                    {
                        bodySkinnedMesh = smr;
                        break;
                    }
                }
            }
            if (animator != null && animator.isHuman)
            {
                _lIdxInter = animator.GetBoneTransform(HumanBodyBones.LeftIndexIntermediate) ?? animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                _lMidInter = animator.GetBoneTransform(HumanBodyBones.LeftMiddleIntermediate) ?? animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                _lRngInter = animator.GetBoneTransform(HumanBodyBones.LeftRingIntermediate) ?? animator.GetBoneTransform(HumanBodyBones.LeftRingProximal);
                _lLitInter = animator.GetBoneTransform(HumanBodyBones.LeftLittleIntermediate) ?? animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
                _rIdxInter = animator.GetBoneTransform(HumanBodyBones.RightIndexIntermediate) ?? animator.GetBoneTransform(HumanBodyBones.RightIndexProximal);
                _rMidInter = animator.GetBoneTransform(HumanBodyBones.RightMiddleIntermediate) ?? animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                _rRngInter = animator.GetBoneTransform(HumanBodyBones.RightRingIntermediate) ?? animator.GetBoneTransform(HumanBodyBones.RightRingProximal);
                _rLitInter = animator.GetBoneTransform(HumanBodyBones.RightLittleIntermediate) ?? animator.GetBoneTransform(HumanBodyBones.RightLittleProximal);
                _bonesCached = true;
            }
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            UpdateShaderDetection();
        }

        /// <summary>
        /// Auto-calibrates BOTH Vertical (front cleavage apex, +Z forward -> insert -Z into sternum)
        /// and Normal (lower cleavage entrance, +Z downward tilted 9.2 deg -> insert +Y upward through cleavage)
        /// sockets directly from the actual character breast mesh (matching GPZSocketUtil.cs official math!).
        /// </summary>
        public void CalibrateCleavageSockets(bool force = false)
        {
            if (_socketsCalibrated && !force) return;
            if (!_bonesCached || bodySkinnedMesh == null || softBody == null) CacheReferences();
            if (softBody == null || softBody.chestBone == null || softBody.breastLeft == null || softBody.breastRight == null) return;

            Transform chest = softBody.chestBone;
            Vector3 bMidChest = 0.5f * (chest.InverseTransformPoint(softBody.breastLeft.position) +
                                        chest.InverseTransformPoint(softBody.breastRight.position));
            float len = Mathf.Max(0.10f, softBody.rigTuning.springLength);
            float rad = Mathf.Max(0.045f, softBody.rigTuning.collisionRadius);

            // Fallback estimates in Chest local space
            Vector3 vertPosChest = new Vector3(bMidChest.x, bMidChest.y - 0.012f, bMidChest.z + len * 0.78f);
            Vector3 normPosChest = new Vector3(bMidChest.x, bMidChest.y - rad * 0.92f, bMidChest.z + len * 0.46f);

            // Refine directly from STRICTLY BREAST-WEIGHTED Milltina_body vertices (never belly/ribcage!)
            // Handles Cow0 / Cow100 / PlusXL accurately!
            float cleavageHeightM = Mathf.Clamp(rad * 1.75f, 0.09f, 0.15f);
            if (bodySkinnedMesh != null && bodySkinnedMesh.sharedMesh != null)
            {
                var mesh = bodySkinnedMesh.sharedMesh;
                var bones = bodySkinnedMesh.bones;
                var bws = mesh.boneWeights;
                var bBoneSet = new System.Collections.Generic.HashSet<int>();
                var chestBoneSet = new System.Collections.Generic.HashSet<int>();
                var tL = new System.Collections.Generic.HashSet<Transform>(softBody.breastLeft.GetComponentsInChildren<Transform>(true));
                var tR = new System.Collections.Generic.HashSet<Transform>(softBody.breastRight.GetComponentsInChildren<Transform>(true));
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] == null) continue;
                    if (tL.Contains(bones[bi]) || tR.Contains(bones[bi])) bBoneSet.Add(bi);
                    else if (bones[bi] == chest || bones[bi] == chest.parent) chestBoneSet.Add(bi);
                }

                var tmpBake = new Mesh();
                bool prevOff = bodySkinnedMesh.updateWhenOffscreen;
                bool prevForce = bodySkinnedMesh.forceMatrixRecalculationPerRender;
                bodySkinnedMesh.updateWhenOffscreen = true;
                bodySkinnedMesh.forceMatrixRecalculationPerRender = true;
                bodySkinnedMesh.BakeMesh(tmpBake);
                bodySkinnedMesh.updateWhenOffscreen = prevOff;
                bodySkinnedMesh.forceMatrixRecalculationPerRender = prevForce;

                var verts = tmpBake.vertices;
                var l2w = bodySkinnedMesh.transform.localToWorldMatrix;

                float bestFrontZ = -999f, bestFrontY = bMidChest.y;
                float breastMinY = 999f, breastMaxY = -999f;
                float cleavMinY = 999f, cleavMaxY = -999f;
                float cleavFrontZ = -999f, sternumFloorZ = 999f;
                float sumCleavZ = 0f, sumCleavY = 0f;
                int cleavCount = 0;

                for (int i = 0; i < verts.Length && i < bws.Length; i++)
                {
                    var bw = bws[i];
                    float wB = (bBoneSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                             + (bBoneSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                             + (bBoneSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                             + (bBoneSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);

                    Vector3 cp = chest.InverseTransformPoint(l2w.MultiplyPoint3x4(verts[i]));

                    // True sternum floor (胸板表面): MINIMUM front-facing Z (cp.z > 0.01m) at strict midline |x| < 1.5cm!
                    // (Avoids MAX which falsely grabbed BlendShape-bulged inner-breast skin!)
                    if (cp.z > 0.01f && Mathf.Abs(cp.x - bMidChest.x) < 0.015f && Mathf.Abs(cp.y - bMidChest.y) < 0.055f)
                    {
                        if (cp.z < sternumFloorZ) sternumFloorZ = cp.z;
                    }

                    // Strictly breast-weighted skin only (excludes belly, waist, ribs!)
                    if (wB < 0.25f) continue;

                    if (cp.y < breastMinY) breastMinY = cp.y;
                    if (cp.y > breastMaxY) breastMaxY = cp.y;
                    if (cp.z > bestFrontZ)
                    {
                        bestFrontZ = cp.z;
                        bestFrontY = cp.y;
                    }

                    // Inner cleavage wall vertices (closest to midline |x| < 0.040m, forward of bone roots)
                    if (Mathf.Abs(cp.x - bMidChest.x) < 0.040f && cp.z > bMidChest.z + 0.02f)
                    {
                        if (cp.y < cleavMinY) cleavMinY = cp.y;
                        if (cp.y > cleavMaxY) cleavMaxY = cp.y;
                        if (cp.z > cleavFrontZ) cleavFrontZ = cp.z;
                        sumCleavZ += cp.z;
                        sumCleavY += cp.y;
                        cleavCount++;
                    }
                }
                UnityEngine.Object.DestroyImmediate(tmpBake);

                float midBreastY = (breastMinY < 900f && breastMaxY > -900f) ? 0.5f * (breastMinY + breastMaxY) : bMidChest.y;
                float avgCleavZ  = cleavCount > 0 ? (sumCleavZ / cleavCount) : (bMidChest.z + len * 0.52f);
                float avgCleavY  = cleavCount > 0 ? (sumCleavY / cleavCount) : midBreastY;
                float botCleavY  = cleavMinY < 900f ? cleavMinY : (breastMinY < 900f ? breastMinY : bMidChest.y - rad * 0.85f);
                float topCleavY  = cleavMaxY > -900f ? cleavMaxY : (breastMaxY > -900f ? breastMaxY : bMidChest.y + rad * 0.85f);
                cleavageHeightM  = Mathf.Clamp(topCleavY - botCleavY, 0.085f, 0.16f);

                if (cleavFrontZ > -900f || bestFrontZ > -900f)
                {
                    // Vertical Socket: actual front of the midline cleavage valley (NOT protruding out to nipple tips!)
                    float frontCleavZ = cleavFrontZ > -900f ? cleavFrontZ : bestFrontZ;
                    vertPosChest = new Vector3(bMidChest.x, Mathf.Lerp(bestFrontY, avgCleavY, 0.50f), frontCleavZ);
                    if (sternumFloorZ < 900f)
                    {
                        CalibratedCleavageDepthMeters = Mathf.Clamp(frontCleavZ - sternumFloorZ, 0.04f, 0.18f);
                    }
                }
                // Normal Socket: right at the lower cleavage entrance BETWEEN the two breasts (never down at belly!),
                // Z positioned snugly inside the inner cleavage sandwich (midway between sternum and inner breast wall)
                float normZ = Mathf.Lerp(bMidChest.z + 0.055f, avgCleavZ, 0.55f);
                normPosChest = new Vector3(bMidChest.x, botCleavY, normZ);
            }
            CalibratedCleavageHeightMeters = cleavageHeightM;

            // Vertical Socket: +Z points FORWARD out of chest (so insertion axis -Z points BACKWARD into cleavage!)
            _verticalSocketLocalPosChest = vertPosChest;
            _verticalSocketLocalRotChest = Quaternion.identity;

            // Normal Socket: +Z points DOWNWARD tilted 9.2 deg (GPZSocketUtil TiltDeg = 9.2f) so insertion axis -Z goes UPWARD through cleavage!
            _normalSocketLocalPosChest = normPosChest;
            _normalSocketLocalRotChest = Quaternion.AngleAxis(-9.2f, Vector3.right) * Quaternion.LookRotation(Vector3.down, Vector3.forward);

            _socketsCalibrated = true;
        }

        /// <summary>
        /// Returns the live world-space socket entrance position and insertion direction (-socket.forward = INTO cleavage)
        /// for the requested CleavageSocketMode. Moves dynamically with the character's Chest & Breast lift!
        /// </summary>
        public bool GetLiveCleavageSocketWorld(CleavageSocketMode mode, out Vector3 entranceWorld, out Vector3 insertDirWorld)
        {
            entranceWorld = transform.position;
            insertDirWorld = -transform.forward;
            if (mode == CleavageSocketMode.None) return false;
            if (!_socketsCalibrated) CalibrateCleavageSockets();
            if (softBody == null || softBody.chestBone == null) return false;

            Transform chest = softBody.chestBone;
            // Live tracking with soft-body breast lift so socket stays centered in the cleavage!
            float trackGain = (mode == CleavageSocketMode.Normal) ? 0.85f : 0.55f;
            Vector3 liftTrackChest = 0.5f * (softBody.LastLeftSelfGrabOffsetChest + softBody.LastRightSelfGrabOffsetChest) * trackGain;

            if (mode == CleavageSocketMode.Vertical)
            {
                entranceWorld = chest.TransformPoint(_verticalSocketLocalPosChest + liftTrackChest);
                Vector3 outDirW = (chest.rotation * _verticalSocketLocalRotChest) * Vector3.forward;
                insertDirWorld = (-outDirW).normalized;
                return true;
            }
            else
            {
                // ForearmCradleHug + PlusXL only: PlusXL's taller (19.8cm) breasts hang ~4cm lower at rest than Cow100,
                // so align the Normal socket base upward (~+3.2cm, matching Cow100's ~0.339m plug height) while PlusXL's
                // breasts sit lower inside the widened wrist-grip arm cradle -> uniform tip exposure across all 3 variants!
                if (handRig != null && handRig.ActiveContactMode == HandContactMode.ForearmCradleHug)
                {
                    float xlT = Mathf.Clamp01((softBody.rigTuning.collisionRadius - 0.072f) / 0.008f);
                    liftTrackChest.y += 0.042f * xlT;
                }
                else if (handRig != null && handRig.ActiveContactMode == HandContactMode.LateralArmSqueeze)
                {
                    // LateralArmSqueeze + PlusXL only: align Normal socket Y upward so peak-up burial & low-point exposure match Cow0/Cow100!
                    float xlT = Mathf.Clamp01((softBody.rigTuning.collisionRadius - 0.072f) / 0.008f);
                    liftTrackChest.y += 0.035f * xlT;
                }
                entranceWorld = chest.TransformPoint(_normalSocketLocalPosChest + liftTrackChest);
                Vector3 outDirW = (chest.rotation * _normalSocketLocalRotChest) * Vector3.forward;
                insertDirWorld = (-outDirW).normalized;
                return true;
            }
        }

        private void UpdateShaderDetection()
        {
            IsUsingGPZShader = false;
            if (bodySkinnedMesh == null) return;
            foreach (var m in bodySkinnedMesh.sharedMaterials)
            {
                if (m != null && m.shader != null && m.shader.name.IndexOf("GPZ", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    IsUsingGPZShader = true;
                    break;
                }
            }
        }

        private void LateUpdate()
        {
            ApplyGPZContactsToRenderer();
        }

        /// <summary>
        /// Deterministic per-frame update (invoked automatically in LateUpdate AND right after
        /// SelfHandBreastRigController.StepPostSoftBodyContactIK() in batchmode preview recording!).
        /// </summary>
        public void ApplyGPZContactsToRenderer()
        {
            if (!_bonesCached || bodySkinnedMesh == null || softBody == null) CacheReferences();
            if (bodySkinnedMesh == null || softBody == null || softBody.breastLeft == null || softBody.breastRight == null) return;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            UpdateShaderDetection();

            float w = handRig != null ? Mathf.Clamp01(Mathf.Max(handRig.CurrentSelfGrabWeight, handRig.CurrentBodyFitWeight)) : 0f;
            float sizeScale = Mathf.Clamp(softBody.rigTuning.collisionRadius / 0.068f, 0.85f, 1.35f);
            Vector3 breastMidWorld = 0.5f * (softBody.breastLeft.position + softBody.breastRight.position);

            bool isArmHug = handRig != null && (handRig.ActiveContactMode == HandContactMode.ForearmCradleHug
                || handRig.ActiveContactMode == HandContactMode.LateralArmSqueeze);

            // 1. Populate GPZ_TouchSelf:
            //    - BreastSurfaceSocketIK: 8 finger-only pads (4L + 4R)
            //    - ForearmCradleHug: 8 smooth overlapping forearm-contour spheres (4L + 4R) creating a continuous arm crease!
            int selfCount = 0;
            if (enableTouchDent && w > 0.02f && handRig != null)
            {
                if (isArmHug)
                {
                    // ForearmCradleHug: disable self-hand/finger GPZ_TouchSelf dimples entirely (ZERO hand-on-breast touch!).
                    // Underside forearm indentation & flesh bulge are driven cleanly & smoothly by GPZ_Squish alone.
                    if (enableArmHugTouchDimples && armTouchDepthMeters > 1e-4f)
                    {
                        Vector3 botL = handRig.LastBreastBottomWorldL;
                        Vector3 botR = handRig.LastBreastBottomWorldR;
                        Transform ch = softBody.chestBone;
                        Vector3 latAxis = ch != null ? ch.right : Vector3.right;
                        Vector3 pNrmL = handRig.LastForearmPressNormalWorldL.sqrMagnitude > 1e-4f ? handRig.LastForearmPressNormalWorldL.normalized : Vector3.up;
                        Vector3 pNrmR = handRig.LastForearmPressNormalWorldR.sqrMagnitude > 1e-4f ? handRig.LastForearmPressNormalWorldR.normalized : Vector3.up;
                        float spanX = 0.026f * sizeScale;
                        float[] offsets = { -spanX, 0f, +spanX };
                        for (int k = 0; k < offsets.Length; k++)
                            PushTouchPoint(_touchSelfMats, _touchSelfData, ref selfCount, botL + latAxis * offsets[k] + pNrmL * 0.002f);
                        for (int k = 0; k < offsets.Length; k++)
                            PushTouchPoint(_touchSelfMats, _touchSelfData, ref selfCount, botR + latAxis * offsets[k] + pNrmR * 0.002f);
                    }
                }
                else
                {
                    Vector3 nL = handRig.GetLeftPalmInnerNormalWorld();
                    Vector3 nR = handRig.GetRightPalmInnerNormalWorld();

                    if (_lIdxInter != null) PushTouchPoint(_touchSelfMats, _touchSelfData, ref selfCount, _lIdxInter.position + nL * fingerTouchEmbedMeters);
                    if (_lMidInter != null) PushTouchPoint(_touchSelfMats, _touchSelfData, ref selfCount, _lMidInter.position + nL * fingerTouchEmbedMeters);
                    if (_lRngInter != null) PushTouchPoint(_touchSelfMats, _touchSelfData, ref selfCount, _lRngInter.position + nL * fingerTouchEmbedMeters);
                    if (_lLitInter != null) PushTouchPoint(_touchSelfMats, _touchSelfData, ref selfCount, _lLitInter.position + nL * fingerTouchEmbedMeters);

                    if (_rIdxInter != null) PushTouchPoint(_touchSelfMats, _touchSelfData, ref selfCount, _rIdxInter.position + nR * fingerTouchEmbedMeters);
                    if (_rMidInter != null) PushTouchPoint(_touchSelfMats, _touchSelfData, ref selfCount, _rMidInter.position + nR * fingerTouchEmbedMeters);
                    if (_rRngInter != null) PushTouchPoint(_touchSelfMats, _touchSelfData, ref selfCount, _rRngInter.position + nR * fingerTouchEmbedMeters);
                    if (_rLitInter != null) PushTouchPoint(_touchSelfMats, _touchSelfData, ref selfCount, _rLitInter.position + nR * fingerTouchEmbedMeters);
                }
            }
            FinalizeTouchArray(_touchSelfMats, _touchSelfData, selfCount, breastMidWorld);
            LastActiveSelfTouchCount = selfCount;

            // 2. Populate GPZ_Touch (OpenXR VR player hands from SoftBodyContactSource.ActiveSources!)
            int otherCount = 0;
            if (enableTouchDent)
            {
                foreach (var src in SoftBodyContactSource.ActiveSources)
                {
                    if (src == null || !src.isActiveAndEnabled) continue;
                    if (otherCount >= 8) break;
                    PushTouchPoint(_touchOtherMats, _touchOtherData, ref otherCount, src.ContactWorldPosition);
                }
            }
            FinalizeTouchArray(_touchOtherMats, _touchOtherData, otherCount, breastMidWorld);
            LastActiveOtherTouchCount = otherCount;

            // 3. Populate GPZ_Squish (Left contact -> SqC Ray A, Right contact -> SqH Ray B)
            float squishDistL = 1.0f;
            float squishDistR = 1.0f;
            float rayLen = 0.26f;
            float stopMin = 0.012f;
            float activePlateRad = (isArmHug ? armPlateRadiusMeters : basePlateRadiusMeters) * sizeScale;
            float activePressM = isArmHug ? armSquishPressMeters : palmSquishPressMeters;
            float plateRad = activePlateRad;
            float farDepth = 0.14f * sizeScale;

            if (enablePalmSquishBulge && w > 0.02f && handRig != null)
            {
                Vector3 contactL = isArmHug ? handRig.LastForearmContactWorldL : handRig.GetLeftPalmWorldPosition();
                Vector3 pressNrmL = isArmHug ? handRig.LastForearmPressNormalWorldL : handRig.GetLeftPalmInnerNormalWorld();
                Vector3 contactR = isArmHug ? handRig.LastForearmContactWorldR : handRig.GetRightPalmWorldPosition();
                Vector3 pressNrmR = isArmHug ? handRig.LastForearmPressNormalWorldR : handRig.GetRightPalmInnerNormalWorld();

                Vector3 centerL = isArmHug
                    ? handRig.LastBreastMoundCenterWorldL
                    : EstimateBreastMoundCenter(softBody.breastLeft, contactL, pressNrmL, softBody.rigTuning.collisionRadius);
                Vector3 dirL = -pressNrmL;
                BuildSquishFrame(_sqCMats, _sqCData, centerL, dirL);
                float distToContactL = Vector3.Dot(contactL - centerL, dirL);
                float stopPlaneL = Mathf.Clamp(distToContactL - activePressM * w, stopMin, rayLen);
                squishDistL = Mathf.Clamp01(stopPlaneL / rayLen);

                Vector3 centerR = isArmHug
                    ? handRig.LastBreastMoundCenterWorldR
                    : EstimateBreastMoundCenter(softBody.breastRight, contactR, pressNrmR, softBody.rigTuning.collisionRadius);
                Vector3 dirR = -pressNrmR;
                BuildSquishFrame(_sqHMats, _sqHData, centerR, -dirR);
                float distToContactR = Vector3.Dot(contactR - centerR, dirR);
                float stopPlaneR = Mathf.Clamp(distToContactR - activePressM * w, stopMin, rayLen);
                squishDistR = Mathf.Clamp01(stopPlaneR / rayLen);
            }
            else
            {
                _sqCMats[8] = Matrix4x4.identity;
                _sqCData[8] = Vector4.zero;
                _sqHMats[8] = Matrix4x4.identity;
                _sqHData[8] = Vector4.zero;
            }
            LastSquishDistL = squishDistL;
            LastSquishDistR = squishDistR;

            // 4. Populate GPZ_Dent + GPZ_RodShadow from LIVE Moving Socket vs WORLD-FIXED Plug!
            //    Plug stays 100% fixed in world space (base -> tip along plugTransform.forward);
            //    insertion depth is determined purely by the relative motion of the cleavage socket!
            bool dentActive = false;
            float dentDepthM = 0f;
            float dentTipN = -1f;
            Vector3 originOS = Vector3.zero;
            Vector3 axisOS = Vector3.back;
            bool isVert = activeSocketMode == CleavageSocketMode.Vertical;

            if (enableCleavageDent && worldPlugTransform != null && worldPlugTransform.gameObject.activeInHierarchy &&
                GetLiveCleavageSocketWorld(activeSocketMode, out Vector3 socketWorld, out Vector3 insertDirWorld))
            {
                if (enableSoftPlugTilt)
                {
                    Vector3 toSock = socketWorld - worldPlugTransform.position;
                    if (toSock.sqrMagnitude > 1e-6f)
                    {
                        Quaternion desiredRot = Quaternion.LookRotation(toSock.normalized, Vector3.up);
                        worldPlugTransform.rotation = Quaternion.Slerp(worldPlugTransform.rotation, desiredRot, 0.25f);
                    }
                }

                Vector3 plugBaseW = worldPlugTransform.position;
                Vector3 plugAxisW = worldPlugTransform.forward.normalized;
                Vector3 plugTipW  = plugBaseW + plugAxisW * plugLengthMeters;

                // Depth along the actual plug axis relative to the moving cleavage socket entrance!
                // Positive depth = plug tip has entered past the socket entrance into the cleavage!
                float depthAlongPlug = Vector3.Dot(plugTipW - socketWorld, plugAxisW);
                // Lateral offset check (only engage dent when plug is near the cleavage!)
                Vector3 closestOnPlug = plugBaseW + plugAxisW * Mathf.Clamp(Vector3.Dot(socketWorld - plugBaseW, plugAxisW), 0f, plugLengthMeters);
                float lateralDist = Vector3.Distance(socketWorld, closestOnPlug);

                if (depthAlongPlug > 0.001f && lateralDist < 0.14f)
                {
                    dentActive = true;
                    dentDepthM = Mathf.Clamp(depthAlongPlug, 0f, dentReachMeters);
                    dentTipN = dentDepthM / Mathf.Max(0.01f, dentReachMeters);

                    // Place GPZ_Dent capsule origin right on the actual plug line at the socket entrance plane
                    // in SkinnedMeshRenderer object space (Unity sets unity_ObjectToWorld = TRS(rootBone.pos, rootBone.rot, 1))
                    // so BOTH GPZ_Dent (vertex pOS) and GPZ_RodShadow (mul(LIL_MATRIX_I_M, positionWS)) align sub-millimeter!
                    Vector3 entryOnPlugW = plugTipW - plugAxisW * dentDepthM;
                    Transform osSpace = bodySkinnedMesh.rootBone != null ? bodySkinnedMesh.rootBone : bodySkinnedMesh.transform;
                    Quaternion invOsRot = Quaternion.Inverse(osSpace.rotation);
                    originOS = invOsRot * (entryOnPlugW - osSpace.position);
                    axisOS   = (invOsRot * plugAxisW).normalized;
                }
            }
            LastDentActive = dentActive;
            LastDentDepthMeters = dentDepthM;
            LastDentTipN = dentTipN;

            // 5. Push everything cleanly via MaterialPropertyBlock (never mutates shared .mat assets!)
            bodySkinnedMesh.GetPropertyBlock(_mpb);
            _mpb.SetFloat(IdAvatarScale, 1.0f);
            _mpb.SetFloat(IdBaseScale, 1.0f);
            _mpb.SetFloat(IdSizeScale, 1.0f);

            // GPZ_Dent + GPZ_RodShadow
            _mpb.SetFloat(IdDentEnable, enableCleavageDent ? 1.0f : 0.0f);
            _mpb.SetFloat(IdDentOn, dentActive ? 1.0f : 0.0f);
            _mpb.SetFloat(IdTipN, dentTipN);
            _mpb.SetFloat(IdReach, Mathf.Max(0.01f, dentReachMeters));
            _mpb.SetVector(IdOrigin, new Vector4(originOS.x, originOS.y, originOS.z, 0f));
            _mpb.SetVector(IdAxis, new Vector4(axisOS.x, axisOS.y, axisOS.z, 0f));
            _mpb.SetFloat(IdSegment, dentSegmentMeters);
            float baseDentRad = isVert ? verticalDentRadiusMeters : (isArmHug ? armNormalDentRadiusMeters : normalDentRadiusMeters);
            float baseDentDep = isVert ? verticalDentDepthMeters  : (isArmHug ? armNormalDentDepthMeters  : normalDentDepthMeters);
            _mpb.SetFloat(IdDentRadius, baseDentRad * sizeScale);
            _mpb.SetFloat(IdDentDepth, baseDentDep * sizeScale);
            _mpb.SetFloat(IdDentShape, dentShape);
            _mpb.SetFloat(IdDentInside, dentInside);
            _mpb.SetFloat(IdDentSink, dentSinkMeters);
            _mpb.SetFloat(IdDentNormal, 1.0f);
            _mpb.SetFloat(IdDentNormalEps, 0.004f);
            _mpb.SetFloat(IdDentFadeIn, dentFadeInMeters);

            bool rodOn = enableRodShadow && dentActive;
            _mpb.SetFloat(IdRodEnable, rodOn ? 1.0f : 0.0f);
            _mpb.SetFloat(IdRodIntensity, rodCastIntensity);
            _mpb.SetFloat(IdRodAO, rodContactAO);
            _mpb.SetFloat(IdRodRadius, rodRadiusMeters);
            _mpb.SetFloat(IdRodSoft, rodSoftnessMeters);
            _mpb.SetFloat(IdRodLength, rodLengthMeters);
            _mpb.SetFloat(IdRodReach, rodReachMeters);

            // GPZ_Touch
            _mpb.SetMatrixArray(IdTouchSelfMat, _touchSelfMats);
            _mpb.SetVectorArray(IdTouchSelfDat, _touchSelfData);
            _mpb.SetMatrixArray(IdTouchOtherMat, _touchOtherMats);
            _mpb.SetVectorArray(IdTouchOtherDat, _touchOtherData);

            bool anyTouch = enableTouchDent && (selfCount > 0 || otherCount > 0);
            float activeTouchDepth = isArmHug ? armTouchDepthMeters : touchDepthMeters;
            float activeTouchRad = isArmHug ? armTouchRadiusMeters : touchRadiusMeters;
            _mpb.SetFloat(IdTouchEnable, anyTouch ? 1.0f : 0.0f);
            _mpb.SetFloat(IdTouchDepth, activeTouchDepth * Mathf.Max(w, otherCount > 0 ? 1.0f : 0.0f));
            _mpb.SetFloat(IdTouchRadius, activeTouchRad * sizeScale);
            _mpb.SetFloat(IdTouchNormalEps, touchNormalEpsMeters);
            _mpb.SetFloat(IdTouchRange, touchRangeMeters);

            // GPZ_Squish
            _mpb.SetMatrixArray(IdSqCMat, _sqCMats);
            _mpb.SetVectorArray(IdSqCDat, _sqCData);
            _mpb.SetMatrixArray(IdSqHMat, _sqHMats);
            _mpb.SetVectorArray(IdSqHDat, _sqHData);

            bool squishOn = enablePalmSquishBulge && w > 0.02f;
            float activeSqMax = isArmHug ? EffectiveArmSquishMaxMeters : squishMaxMeters;
            float activeSqFall = isArmHug ? armSquishFalloffMeters : squishFalloffMeters;
            float activeSqSpread = isArmHug ? armSquishSpreadBulge : squishSpreadBulge;
            _mpb.SetFloat(IdSquishEnable, squishOn ? 1.0f : 0.0f);
            _mpb.SetFloat(IdSquishUnit, 1.0f);
            _mpb.SetFloat(IdSquishMode, 0.0f);
            _mpb.SetFloat(IdSquishStrength, squishStrength * w);
            _mpb.SetFloat(IdSquishMax, activeSqMax * sizeScale);
            _mpb.SetFloat(IdSquishFalloff, activeSqFall * sizeScale);
            _mpb.SetFloat(IdSquishSpread, activeSqSpread);
            _mpb.SetFloat(IdSquishBias, 0.0f);
            _mpb.SetFloat(IdSquishLayer, 0.0f);
            _mpb.SetFloat(IdSquishShade, squishShadeDepthMeters);
            _mpb.SetColor(IdSquishShadeColor, squishShadeColor);

            _mpb.SetFloat(IdSquishDist, squishDistL);
            _mpb.SetFloat(IdSquishDistB, squishDistR);
            _mpb.SetFloat(IdSquishDistD, 1.0f);
            _mpb.SetVector(IdSquishRay, new Vector4(rayLen, stopMin, plateRad, squishOn ? 1.0f : 0.0f));
            _mpb.SetVector(IdSquishRayB, new Vector4(rayLen, stopMin, plateRad, squishOn ? 1.0f : 0.0f));
            _mpb.SetVector(IdSquishRayD, new Vector4(0.25f, 0.0f, 0.2f, 0.0f));
            _mpb.SetVector(IdSquishLocal, new Vector4(0f, 0f, 0f, farDepth));
            _mpb.SetVector(IdSquishLocalB, new Vector4(0f, 0f, 0f, farDepth));
            _mpb.SetVector(IdSquishLocalD, new Vector4(0f, 0f, 0f, 0.14f));

            bodySkinnedMesh.SetPropertyBlock(_mpb);
        }

        private static Vector3 EstimateBreastMoundCenter(Transform breastBone, Vector3 palmWorld, Vector3 palmInnerNormal, float collisionRadius)
        {
            return palmWorld + palmInnerNormal * Mathf.Max(0.045f, collisionRadius * 0.92f);
        }

        private static void PushTouchPoint(Matrix4x4[] mats, Vector4[] data, ref int count, Vector3 worldPos)
        {
            if (count >= 8) return;
            mats[count] = Matrix4x4.TRS(worldPos, Quaternion.identity, Vector3.one);
            data[count] = Vector4.zero;
            count++;
        }

        private static void FinalizeTouchArray(Matrix4x4[] mats, Vector4[] data, int count, Vector3 receiverCenterWorld)
        {
            for (int i = count; i < 8; i++)
            {
                mats[i] = Matrix4x4.identity;
                data[i] = Vector4.zero;
            }
            mats[8] = Matrix4x4.TRS(receiverCenterWorld, Quaternion.identity, Vector3.one);
            data[8] = new Vector4(0f, IntBitsToFloat(count), 0f, 0f);
        }

        private static void BuildSquishFrame(Matrix4x4[] mats, Vector4[] data, Vector3 originWorld, Vector3 zAxisWorld)
        {
            Vector3 z = zAxisWorld.sqrMagnitude > 1e-6f ? zAxisWorld.normalized : Vector3.forward;
            Vector3 upHint = Mathf.Abs(Vector3.Dot(z, Vector3.up)) < 0.92f ? Vector3.up : Vector3.right;
            Vector3 x = Vector3.Cross(upHint, z).normalized;
            Vector3 y = Vector3.Cross(z, x).normalized;

            Matrix4x4 m = Matrix4x4.identity;
            m.SetColumn(0, new Vector4(x.x, x.y, x.z, 0f));
            m.SetColumn(1, new Vector4(y.x, y.y, y.z, 0f));
            m.SetColumn(2, new Vector4(z.x, z.y, z.z, 0f));
            m.SetColumn(3, new Vector4(originWorld.x, originWorld.y, originWorld.z, 1f));
            mats[8] = m;
            data[8] = new Vector4(0f, IntBitsToFloat(1), 0f, 0f);
        }

        private static float IntBitsToFloat(int value)
        {
            return BitConverter.ToSingle(BitConverter.GetBytes(value), 0);
        }

        /// <summary>
        /// Samples live baked midline sternum Z at Bottom (15%), Mid (55%), and Top (88%) of the plug height,
        /// plus the lower-cleavage front Z right around the rear/bottom end of the socket (y in [baseY-5mm, baseY+32mm]).
        /// Used by both diagnostic and preview pipelines so plug calibration is 100% identical.
        /// </summary>
        public static void SampleSternumAndLowerCleavageZ(
            SkinnedMeshRenderer bodySmr,
            Mesh tmpBake,
            Transform chestBone,
            List<int> breastVerts,
            float centerX,
            float baseY,
            float plugLen,
            out float botStZ,
            out float midStZ,
            out float topStZ,
            out float lowerCleavFrontZ)
        {
            botStZ = 999f;
            midStZ = 999f;
            topStZ = 999f;
            lowerCleavFrontZ = -999f;
            if (bodySmr == null || tmpBake == null || chestBone == null) return;

            bodySmr.forceMatrixRecalculationPerRender = true;
            bodySmr.updateWhenOffscreen = true;
            bodySmr.BakeMesh(tmpBake);
            var vv = tmpBake.vertices;
            var l2w = bodySmr.transform.localToWorldMatrix;

            float yBot = baseY + plugLen * 0.15f;
            float yMid = baseY + plugLen * 0.55f;
            float yTop = baseY + plugLen * 0.88f;

            for (int vi = 0; vi < vv.Length; vi += 2)
            {
                Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                if (Mathf.Abs(wp.x - centerX) >= 0.018f) continue;
                Vector3 cp = chestBone.InverseTransformPoint(wp);
                if (cp.z <= 0.01f) continue;
                if (Mathf.Abs(wp.y - yBot) < 0.020f && wp.z < botStZ) botStZ = wp.z;
                if (Mathf.Abs(wp.y - yMid) < 0.020f && wp.z < midStZ) midStZ = wp.z;
                if (Mathf.Abs(wp.y - yTop) < 0.020f && wp.z < topStZ) topStZ = wp.z;
            }

            if (breastVerts != null)
            {
                float yLo = baseY - 0.005f;
                float yHi = baseY + 0.032f;
                for (int bi = 0; bi < breastVerts.Count; bi++)
                {
                    int idx = breastVerts[bi];
                    if (idx < 0 || idx >= vv.Length) continue;
                    Vector3 wp = l2w.MultiplyPoint3x4(vv[idx]);
                    if (Mathf.Abs(wp.x - centerX) < 0.045f && wp.y >= yLo && wp.y <= yHi && wp.z > lowerCleavFrontZ)
                        lowerCleavFrontZ = wp.z;
                }
            }
        }

        /// <summary>
        /// Solves a world-fixed Normal cleavage plug with forward Z offset and forward tip tilt (+Z):
        ///   - Priority 1 (Back-frame enclosure): bottom/rear end (plugBaseW) stays strictly inside the lower cleavage
        ///     front surface even when the chest is at its furthest-backward frame (worstBackCleavFrontZ).
        ///   - Priority 2 (Sternum clearance): shifts plugBaseW forward as far as Priority 1 allows, and solves the
        ///     minimum forward tilt (+Z) so BOTH Mid (55%) and Top (88%) clear the sternum at the worst forward frame,
        ///     accounting for the tilted cylinder horizontal half-width (plugRad / cos(theta)).
        /// Keeps exact plugLengthMeters and strictly straight frontal sagittal alignment (axis.x == 0).
        /// </summary>
        public static void ComputeForwardTiltedNormalPlug(
            float centerX,
            float baseY,
            float fallbackBaseZ,
            float plugLen,
            float plugRad,
            float worstBotSternumZ,
            float worstMidSternumZ,
            float worstTopSternumZ,
            float worstBackCleavFrontZ,
            out Vector3 plugBaseW,
            out Vector3 plugTipW,
            out Vector3 plugAxisW,
            float extraDepthInsetMeters = 0f,
            bool shallowCleavageTopPriority = false)
        {
            // Priority 1: keep rear/bottom end strictly enclosed inside lower cleavage at rearmost frame (+3mm margin)
            float maxEnclosedBotZ = worstBackCleavFrontZ < 900f
                ? (worstBackCleavFrontZ - plugRad - 0.003f)
                : 999f;

            // Priority 2a: shift baseZ forward (+Z) to clear lower sternum, strictly clamped by Priority 1
            float safeBotZ = worstBotSternumZ > -900f
                ? (worstBotSternumZ + plugRad + 0.002f)
                : fallbackBaseZ;
            float baseZ = Mathf.Min(Mathf.Max(fallbackBaseZ, safeBotZ), maxEnclosedBotZ) - extraDepthInsetMeters * 0.67f;

            // Priority 2b: solve exact minimum forward tilt (+Z) so BOTH Mid (55%) and Top (88%) clear sternum
            // (On shallow-cleavage variants like Big100_Cow0 Motions 1&2, relax Mid so Top sternum governs instead of over-tilting to +40 deg!)
            float midExtraRelax = shallowCleavageTopPriority ? 0.022f : 0f;
            float dz = 0f;
            for (int iter = 0; iter < 3; iter++)
            {
                float dyCur = Mathf.Sqrt(Mathf.Max(0.0004f, plugLen * plugLen - dz * dz));
                float cosTheta = Mathf.Clamp(dyCur / plugLen, 0.55f, 1.0f);
                float effRadZ = plugRad / cosTheta;

                float reqDz = -plugLen * 0.16f; // natural -9.2 deg back-tilt baseline when sternum has ample room
                if (worstMidSternumZ > -900f)
                {
                    float reqMid = (worstMidSternumZ + effRadZ + 0.002f - extraDepthInsetMeters * 1.10f - midExtraRelax - baseZ) / 0.55f;
                    if (reqMid > reqDz) reqDz = reqMid;
                }
                if (worstTopSternumZ > -900f)
                {
                    float reqTop = (worstTopSternumZ + effRadZ + 0.002f - extraDepthInsetMeters * 0.25f - baseZ) / 0.88f;
                    if (reqTop > reqDz) reqDz = reqTop;
                }
                dz = Mathf.Clamp(reqDz, -plugLen * 0.25f, plugLen * 0.65f);
            }

            float dy = Mathf.Sqrt(Mathf.Max(0.0004f, plugLen * plugLen - dz * dz));
            plugAxisW = new Vector3(0f, dy, dz).normalized;
            plugBaseW = new Vector3(centerX, baseY, baseZ);
            plugTipW  = plugBaseW + plugAxisW * plugLen;
        }
    }
}
