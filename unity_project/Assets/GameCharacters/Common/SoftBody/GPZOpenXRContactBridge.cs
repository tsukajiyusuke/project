using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Cleavage / Nipple socket mode matching GPZ official socket definitions:
    ///   - Vertical:    Entrance at front cleavage apex (+Z forward -> insertion axis -Z into sternum; Motions 1 & 2)
    ///   - Normal:      Entrance at bottom cleavage (-Y tilted 9.2 deg -> insertion axis +Y upward through cleavage; Motions 3 & 4)
    ///   - NippleRight: Entrance at right nipple apex (Breast_R +Z -> insertion axis straight into right breast)
    ///   - NippleLeft:  Entrance at left nipple apex (Breast_L +Z -> insertion axis straight into left breast)
    /// </summary>
    public enum CleavageSocketMode
    {
        None = 0,
        Vertical = 1,
        Normal = 2,
        NippleRight = 3,
        NippleLeft = 4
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

        [Header("GPZ_Real (Real-Shape Rod Contact Dent + Pixel Normal — GPZ v2 Real Extension)")]
        [Tooltip("When enabled, replaces legacy socket-fixed GPZ_Dent with world-space real-rod capsule pushback (GPZ_RealDent + GPZ_RealPixelNormal).")]
        public bool useRealDentMode = true;
        [Range(0.5f, 2.0f)] public float realRadiusScale = 1.0f;
        [Range(0.0f, 0.02f)] public float realMarginMeters = 0.003f;
        [Range(0.0f, 0.10f)] public float realSoftnessMeters = 0.020f;
        [Range(0.0f, 0.15f)] public float realMaxDepthMeters = 0.050f;
        [Range(0.0f, 0.20f)] public float realBreastFadeStartMeters = 0.020f;
        [Range(0.0f, 0.30f)] public float realBreastFadeEndMeters = 0.050f;

        [Header("GPZ Nipple Socket & Plug (Official GPZ Nipple Spec: 8cm Plug / 3cm Dent Radius)")]
        [Range(0.04f, 0.20f)] public float nipplePlugLengthMeters = 0.080f;
        [Range(0.006f, 0.030f)] public float nipplePlugRadiusMeters = 0.014f;
        [Range(0.06f, 0.25f)] public float nippleDentReachMeters = 0.125f;
        [Range(0.010f, 0.08f)] public float nippleDentRadiusMeters = 0.030f;
        [Range(0.004f, 0.04f)] public float nippleDentDepthMeters = 0.018f;
        [Range(0.005f, 0.06f)] public float nippleDentFadeInMeters = 0.035f;
        [Tooltip("Minimum tip embed inside un-dented nipple at furthest-back breast frame (u=0) so plug tip NEVER exits the GPU-dented breast.")]
        [Range(0.008f, 0.040f)] public float nippleMinTipEmbedMeters = 0.019f;
        [Tooltip("Target fraction of entire plug length remaining visibly protruding outside the GPU-dented areola ring at deepest insertion u=1 (0.02 = 2%).")]
        [Range(-0.15f, 0.25f)] public float nippleDeepestExposedFraction = 0.02f;
        [Tooltip("Nipple tip protrusion ahead of the r=plugRadius areola ring on un-dented mesh (meters).")]
        [Range(0.0f, 0.010f)] public float nippleAreolaStepMeters = 0.003f;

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

        [Header("External Horizontal Underside Squish Plane (e.g., Supine Partner Torso — 0mm Flush + Flesh Bulge)")]
        public bool externalUndersideSquishEnabled = false;
        public float externalUndersidePlaneY = 0.20f;
        [Range(0f, 1f)] public float externalUndersideSquishStrength = 1.0f;
        [Range(0.010f, 0.080f)] public float externalUndersideSquishMaxMeters = 0.048f;
        [Range(0.004f, 0.035f)] public float externalUndersideFalloffMeters = 0.014f;
        [Range(0f, 1.0f)] public float externalUndersideSpreadBulge = 0.62f;
        [Range(0.08f, 0.35f)] public float externalUndersidePlateRadiusMeters = 0.24f;
        public bool externalUndersideOverrideHands = false;

        private bool _extDentOverrideEnabled;
        private float _extDentRadiusMeters = 0.026f;
        private float _extDentDepthMeters = 0.015f;

        /// <summary>
        /// Optional tighter GPZ_Dent radius/depth override so the dent hugs the 17mm plug snugly without
        /// prying the front cleavage walls apart in front of the plug. Disabled by default -> bit-identical for all existing states.
        /// </summary>
        public void SetExternalDentOverride(bool enabled, float radiusMeters = 0.026f, float depthMeters = 0.015f)
        {
            _extDentOverrideEnabled = enabled;
            _extDentRadiusMeters = Mathf.Clamp(radiusMeters, 0.016f, 0.060f);
            _extDentDepthMeters = Mathf.Clamp(depthMeters, 0.004f, 0.035f);
        }

        public void ClearExternalDentOverride()
        {
            _extDentOverrideEnabled = false;
        }

        private bool _extRealDentOverrideEnabled;
        private float _extRealRadiusScale = 1.0f;
        private float _extRealMarginMeters = 0.003f;
        private float _extRealSoftnessMeters = 0.020f;

        public float EffectiveRealRadiusScale => _extRealDentOverrideEnabled ? _extRealRadiusScale : realRadiusScale;
        public float EffectiveRealMarginMeters => _extRealDentOverrideEnabled ? _extRealMarginMeters : realMarginMeters;
        public float EffectiveRealSoftnessMeters => _extRealDentOverrideEnabled ? _extRealSoftnessMeters : realSoftnessMeters;

        /// <summary>
        /// Optional scoped GPZ_RealDent radius/margin/softness override (e.g., Scene 0 M2..M5 on Cow0/Cow100)
        /// so the GPU channel hugs the actual visual plug tightly without creating air gaps.
        /// Disabled by default -> 100% bit-identical for all other scenes, motions, and body variants.
        /// </summary>
        public void SetExternalRealDentParamsOverride(bool enabled, float radiusScale = 0.82f, float marginMeters = 0.001f, float softnessMeters = 0.014f)
        {
            _extRealDentOverrideEnabled = enabled;
            _extRealRadiusScale = Mathf.Clamp(radiusScale, 0.50f, 1.50f);
            _extRealMarginMeters = Mathf.Clamp(marginMeters, 0.0f, 0.020f);
            _extRealSoftnessMeters = Mathf.Clamp(softnessMeters, 0.004f, 0.060f);
        }

        public void ClearExternalRealDentParamsOverride()
        {
            _extRealDentOverrideEnabled = false;
        }

        [Header("External Front-Wall Breast Squish (Upright Partner Front Contact)")]
        public bool externalFrontWallSquishEnabled = false;
        public float externalFrontWallPlaneZ = 0.14f;
        [Range(0f, 1f)] public float externalFrontWallSquishStrength = 1.0f;
        [Range(0.010f, 0.090f)] public float externalFrontWallSquishMaxMeters = 0.065f;
        [Range(0.004f, 0.035f)] public float externalFrontWallFalloffMeters = 0.008f;
        [Range(0f, 1f)] public float externalFrontWallSpreadBulge = 0.62f;
        [Range(0.08f, 0.35f)] public float externalFrontWallPlateRadiusMeters = 0.24f;

        public void SetExternalFrontWallSquishPlane(
            bool enabled,
            float planeZ = 0.14f,
            float strength = 1.0f,
            float squishMaxMeters = 0.065f,
            float falloffMeters = 0.008f,
            float spreadBulge = 0.62f,
            float plateRadiusMeters = 0.24f)
        {
            externalFrontWallSquishEnabled = enabled;
            externalFrontWallPlaneZ = planeZ;
            externalFrontWallSquishStrength = Mathf.Clamp01(strength);
            externalFrontWallSquishMaxMeters = Mathf.Clamp(squishMaxMeters, 0.010f, 0.090f);
            externalFrontWallFalloffMeters = Mathf.Clamp(falloffMeters, 0.004f, 0.035f);
            externalFrontWallSpreadBulge = Mathf.Clamp01(spreadBulge);
            externalFrontWallPlateRadiusMeters = Mathf.Clamp(plateRadiusMeters, 0.08f, 0.35f);
        }

        public void ClearExternalFrontWallSquishPlane()
        {
            externalFrontWallSquishEnabled = false;
        }

        [Header("External 3D Body-Contour Multi-Capsule Breast Squish (Partner Torso/Pelvis/Thighs)")]
        public bool externalBodyContourEnabled = false;
        private int _extBodyCapCount = 0;
        private readonly Vector4[] _extBodyCapA = new Vector4[8];
        private readonly Vector4[] _extBodyCapB = new Vector4[8];
        private Vector3 _extBodyAabbMin;
        private Vector3 _extBodyAabbMax;
        private float _extBodySoftnessM = 0.014f;
        private float _extBodySmoothK = 0.028f;
        private float _extBodyMaxSpreadM = 0.012f;
        private float _extBodySpreadGain = 0.28f;
        private float _extBodyNormalBlend = 0.65f;
        private float _extBodyShadeDepthM = 0.032f;

        public void SetExternalBodyContourCapsules(
            Vector4[] capA,
            Vector4[] capB,
            int count,
            float softnessMeters = 0.014f,
            float smoothK = 0.028f,
            float maxSpreadMeters = 0.012f,
            float spreadGain = 0.28f,
            float normalBlend = 0.65f,
            float shadeDepthMeters = 0.032f)
        {
            int n = (capA != null && capB != null) ? Mathf.Clamp(Mathf.Min(count, Mathf.Min(capA.Length, capB.Length)), 0, 8) : 0;
            _extBodyCapCount = n;
            externalBodyContourEnabled = n > 0;
            Vector3 aabbMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 aabbMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < 8; i++)
            {
                if (i < n)
                {
                    Vector4 ca = capA[i];
                    Vector4 cb = capB[i];
                    _extBodyCapA[i] = ca;
                    _extBodyCapB[i] = cb;
                    float rad = Mathf.Max(ca.w, 0f);
                    float minX = Mathf.Min(ca.x, cb.x) - rad;
                    float minY = Mathf.Min(ca.y, cb.y) - rad;
                    float minZ = Mathf.Min(ca.z, cb.z) - rad;
                    float maxX = Mathf.Max(ca.x, cb.x) + rad;
                    float maxY = Mathf.Max(ca.y, cb.y) + rad;
                    float maxZ = Mathf.Max(ca.z, cb.z) + rad;
                    if (minX < aabbMin.x) aabbMin.x = minX;
                    if (minY < aabbMin.y) aabbMin.y = minY;
                    if (minZ < aabbMin.z) aabbMin.z = minZ;
                    if (maxX > aabbMax.x) aabbMax.x = maxX;
                    if (maxY > aabbMax.y) aabbMax.y = maxY;
                    if (maxZ > aabbMax.z) aabbMax.z = maxZ;
                }
                else
                {
                    _extBodyCapA[i] = Vector4.zero;
                    _extBodyCapB[i] = Vector4.zero;
                }
            }
            _extBodyAabbMin = n > 0 ? aabbMin : Vector3.zero;
            _extBodyAabbMax = n > 0 ? aabbMax : Vector3.zero;
            _extBodySoftnessM = Mathf.Clamp(softnessMeters, 0.004f, 0.040f);
            _extBodySmoothK = Mathf.Clamp(smoothK, 0.005f, 0.080f);
            _extBodyMaxSpreadM = Mathf.Clamp(maxSpreadMeters, 0.0f, 0.025f);
            _extBodySpreadGain = Mathf.Clamp(spreadGain, 0.0f, 0.60f);
            _extBodyNormalBlend = Mathf.Clamp01(normalBlend);
            _extBodyShadeDepthM = Mathf.Clamp(shadeDepthMeters, 0.008f, 0.080f);
        }

        public void ClearExternalBodyContourCapsules()
        {
            externalBodyContourEnabled = false;
            _extBodyCapCount = 0;
        }

        public bool TryGetExternalBodyContourCapsules(
            out Vector4[] capA,
            out Vector4[] capB,
            out int count,
            out float softnessMeters,
            out float smoothK,
            out float maxSpreadMeters,
            out float spreadGain)
        {
            capA = _extBodyCapA;
            capB = _extBodyCapB;
            count = externalBodyContourEnabled ? _extBodyCapCount : 0;
            softnessMeters = _extBodySoftnessM;
            smoothK = _extBodySmoothK;
            maxSpreadMeters = _extBodyMaxSpreadM;
            spreadGain = _extBodySpreadGain;
            return externalBodyContourEnabled && _extBodyCapCount > 0;
        }

        [Header("External Real-Mesh 2D HeightMap Breast Squish (Exact Supine Partner Anatomy — 0mm Air Squish)")]
        public bool externalHeightMapEnabled = false;
        private PartnerHeightMapAsset _extHeightMapAsset;
        private Matrix4x4 _extHeightMapW2L = Matrix4x4.identity;
        private Matrix4x4 _extHeightMapL2W = Matrix4x4.identity;
        private int _extHeightMapFrame0;
        private int _extHeightMapFrame1;
        private float _extHeightMapFrameFrac;
        private float _extHeightMapSoftnessM = 0.002f;
        private float _extHeightMapMaxSpreadM = 0.012f;
        private float _extHeightMapSpreadGain = 0.28f;
        private float _extHeightMapNormalBlend = 0.65f;
        private float _extHeightMapShadeDepthM = 0.032f;
        private bool _extHeightMapOverrideHands;

        // Motion-transition HeightMap crossfade/sink override (managed strictly by MotionTransitionPoseBlender
        // when blending between two DIFFERENT HeightMap assets, e.g. Lap Seiza M1..M7 <-> ForearmLegGrab M8).
        private bool _hmTransitionOverrideActive;
        private PartnerHeightMapAsset _hmTransitionAsset;
        private Matrix4x4 _hmTransitionW2L = Matrix4x4.identity;
        private Matrix4x4 _hmTransitionL2W = Matrix4x4.identity;
        private int _hmTransitionF0;
        private int _hmTransitionF1;
        private float _hmTransitionFrac;
        private float _hmTransitionSoftM = 0.002f;
        private float _hmTransitionMaxSpreadM = 0.012f;
        private float _hmTransitionSpreadGain = 0.28f;
        private float _hmTransitionNormalBlend = 0.65f;
        private float _hmTransitionShadeDepthM = 0.032f;
        private float _hmTransitionVerticalSinkM;

        public float ExternalHeightMapShadeDepthMeters => _extHeightMapShadeDepthM;

        public void SetHeightMapTransitionSink(float verticalSinkMeters)
        {
            _hmTransitionOverrideActive = false;
            _hmTransitionAsset = null;
            _hmTransitionVerticalSinkM = Mathf.Max(0f, verticalSinkMeters);
        }

        public void SetHeightMapTransitionSnapshotOverride(
            PartnerHeightMapAsset asset,
            Matrix4x4 worldToLocal,
            Matrix4x4 localToWorld,
            int frame0,
            int frame1,
            float frameFrac,
            float softnessMeters,
            float maxSpreadMeters,
            float spreadGain,
            float normalBlend,
            float shadeDepthMeters,
            float verticalSinkMeters)
        {
            _hmTransitionOverrideActive = true;
            _hmTransitionAsset = (asset != null && asset.IsValid) ? asset : null;
            _hmTransitionW2L = worldToLocal;
            _hmTransitionL2W = localToWorld;
            _hmTransitionF0 = frame0;
            _hmTransitionF1 = frame1;
            _hmTransitionFrac = Mathf.Clamp01(frameFrac);
            _hmTransitionSoftM = Mathf.Clamp(softnessMeters, 0.001f, 0.020f);
            _hmTransitionMaxSpreadM = Mathf.Clamp(maxSpreadMeters, 0.0f, 0.025f);
            _hmTransitionSpreadGain = Mathf.Clamp(spreadGain, 0.0f, 0.60f);
            _hmTransitionNormalBlend = Mathf.Clamp01(normalBlend);
            _hmTransitionShadeDepthM = Mathf.Clamp(shadeDepthMeters, 0.008f, 0.080f);
            _hmTransitionVerticalSinkM = Mathf.Max(0f, verticalSinkMeters);
        }

        public void ClearHeightMapTransitionOverride()
        {
            _hmTransitionOverrideActive = false;
            _hmTransitionAsset = null;
            _hmTransitionVerticalSinkM = 0f;
        }

        private bool ResolveEffectiveHeightMap(
            out PartnerHeightMapAsset asset,
            out Matrix4x4 worldToLocal,
            out Matrix4x4 localToWorld,
            out int frame0,
            out int frame1,
            out float frameFrac,
            out float softnessMeters,
            out float maxSpreadMeters,
            out float spreadGain,
            out float normalBlend,
            out float shadeDepthMeters)
        {
            float sinkM = _hmTransitionVerticalSinkM;
            if (_hmTransitionOverrideActive)
            {
                asset = _hmTransitionAsset;
                worldToLocal = _hmTransitionW2L;
                localToWorld = _hmTransitionL2W;
                frame0 = _hmTransitionF0;
                frame1 = _hmTransitionF1;
                frameFrac = _hmTransitionFrac;
                softnessMeters = _hmTransitionSoftM;
                maxSpreadMeters = _hmTransitionMaxSpreadM;
                spreadGain = _hmTransitionSpreadGain;
                normalBlend = _hmTransitionNormalBlend;
                shadeDepthMeters = _hmTransitionShadeDepthM;
            }
            else if (externalHeightMapEnabled && _extHeightMapAsset != null && _extHeightMapAsset.IsValid)
            {
                asset = _extHeightMapAsset;
                worldToLocal = _extHeightMapW2L;
                localToWorld = _extHeightMapL2W;
                frame0 = _extHeightMapFrame0;
                frame1 = _extHeightMapFrame1;
                frameFrac = _extHeightMapFrameFrac;
                softnessMeters = _extHeightMapSoftnessM;
                maxSpreadMeters = _extHeightMapMaxSpreadM;
                spreadGain = _extHeightMapSpreadGain;
                normalBlend = _extHeightMapNormalBlend;
                shadeDepthMeters = _extHeightMapShadeDepthM;
            }
            else
            {
                asset = null;
                worldToLocal = Matrix4x4.identity;
                localToWorld = Matrix4x4.identity;
                frame0 = 0;
                frame1 = 0;
                frameFrac = 0f;
                softnessMeters = 0.002f;
                maxSpreadMeters = 0f;
                spreadGain = 0f;
                normalBlend = 0f;
                shadeDepthMeters = 0.032f;
                return false;
            }

            if (asset == null || !asset.IsValid)
                return false;

            if (sinkM > 1e-5f)
            {
                // Lower HeightMap surface cleanly downward along world Y by sinkM
                worldToLocal = worldToLocal * Matrix4x4.Translate(new Vector3(0f, +sinkM, 0f));
                localToWorld = Matrix4x4.Translate(new Vector3(0f, -sinkM, 0f)) * localToWorld;
            }
            return true;
        }

        public void SetExternalHeightMapSquish(
            PartnerHeightMapAsset asset,
            Matrix4x4 worldToLocal,
            Matrix4x4 localToWorld,
            int frame0 = 0,
            int frame1 = 0,
            float frameFrac = 0f,
            float softnessMeters = 0.002f,
            float maxSpreadMeters = 0.012f,
            float spreadGain = 0.28f,
            float normalBlend = 0.65f,
            float shadeDepthMeters = 0.032f,
            bool overrideHandSquish = false)
        {
            bool valid = asset != null && asset.IsValid;
            externalHeightMapEnabled = valid;
            _extHeightMapAsset = valid ? asset : null;
            _extHeightMapW2L = worldToLocal;
            _extHeightMapL2W = localToWorld;
            _extHeightMapFrame0 = frame0;
            _extHeightMapFrame1 = frame1;
            _extHeightMapFrameFrac = Mathf.Clamp01(frameFrac);
            _extHeightMapSoftnessM = Mathf.Clamp(softnessMeters, 0.001f, 0.020f);
            _extHeightMapMaxSpreadM = Mathf.Clamp(maxSpreadMeters, 0.0f, 0.025f);
            _extHeightMapSpreadGain = Mathf.Clamp(spreadGain, 0.0f, 0.60f);
            _extHeightMapNormalBlend = Mathf.Clamp01(normalBlend);
            _extHeightMapShadeDepthM = Mathf.Clamp(shadeDepthMeters, 0.008f, 0.080f);
            _extHeightMapOverrideHands = valid && overrideHandSquish;
        }

        public void ClearExternalHeightMapSquish()
        {
            externalHeightMapEnabled = false;
            _extHeightMapAsset = null;
            _extHeightMapOverrideHands = false;
            if (_outfitHeightMapWasActive)
                ClearOutfitHeightMapPropertyBlocks();
        }

        public bool TryGetExternalHeightMapSquish(
            out PartnerHeightMapAsset asset,
            out Matrix4x4 worldToLocal,
            out Matrix4x4 localToWorld,
            out int frame0,
            out int frame1,
            out float frameFrac,
            out float softnessMeters,
            out float maxSpreadMeters,
            out float spreadGain,
            out float normalBlend)
        {
            return ResolveEffectiveHeightMap(
                out asset, out worldToLocal, out localToWorld,
                out frame0, out frame1, out frameFrac,
                out softnessMeters, out maxSpreadMeters, out spreadGain, out normalBlend, out _);
        }

        /// <summary>
        /// Exact CPU mirror of HLSL GPZ_HeightMapSquish. Evaluates zero-bias C1 vertical push +
        /// heightfield-reprojected tangential flesh bulge + surface normal blend.
        /// </summary>
        public static Vector3 EvaluateHeightMapSquishWorld(
            Vector3 pW,
            ref Vector3 nW,
            PartnerHeightMapAsset asset,
            Matrix4x4 worldToLocal,
            Matrix4x4 localToWorld,
            int frame0,
            int frame1,
            float frameFrac,
            float softnessM,
            float maxSpreadM,
            float spreadGain,
            float normalBlend,
            float normalBlendScale,
            float breastMidX,
            out float outPushMeters,
            float mask = 1f)
        {
            outPushMeters = 0f;
            if (mask <= 0.001f || asset == null || !asset.IsValid) return pW;
            Vector4 b = asset.boundsXZ;
            if (b.z <= 1e-5f || b.w <= 1e-5f) return pW;

            Vector3 pL = worldToLocal.MultiplyPoint3x4(pW);
            float soft = Mathf.Max(softnessM, 0.001f);
            if (pL.y >= asset.CpuMaxTopY + soft) return pW;
            float invSX = 1f / b.z;
            float invSZ = 1f / b.w;
            float lu = (pL.x - b.x) * invSX;
            float lv = (pL.z - b.y) * invSZ;
            if (lu <= 0f || lu >= 1f || lv <= 0f || lv >= 1f) return pW;

            Vector3 s = asset.SamplePremultipliedUV(lu, lv, frame0, frame1, frameFrac);
            float occ = s.z;
            float tEdge = Mathf.Clamp01((occ - 0.15f) / 0.70f);
            float edgeW = tEdge * tEdge * (3f - 2f * tEdge);
            if (edgeW <= 1e-4f) return pW;

            float topY = s.x / Mathf.Max(occ, 1e-4f);
            float botY = s.y / Mathf.Max(occ, 1e-4f);
            if (pL.y < botY - 0.035f) return pW;

            float pen = topY - pL.y;
            if (pen <= -soft) return pW;

            float smoothPen = (pen >= soft) ? pen : ((pen + soft) * (pen + soft) / (4f * soft));
            float push = smoothPen * edgeW * mask;
            if (push <= 1e-6f) return pW;
            outPushMeters = push;

            float du = 0.012f * invSX;
            float dv = 0.012f * invSZ;
            Vector3 sxP = asset.SamplePremultipliedUV(lu + du, lv, frame0, frame1, frameFrac);
            Vector3 sxM = asset.SamplePremultipliedUV(lu - du, lv, frame0, frame1, frameFrac);
            Vector3 szP = asset.SamplePremultipliedUV(lu, lv + dv, frame0, frame1, frameFrac);
            Vector3 szM = asset.SamplePremultipliedUV(lu, lv - dv, frame0, frame1, frameFrac);
            float hxP = sxP.z > 0.25f ? (sxP.x / sxP.z) : topY;
            float hxM = sxM.z > 0.25f ? (sxM.x / sxM.z) : topY;
            float hzP = szP.z > 0.25f ? (szP.x / szP.z) : topY;
            float hzM = szM.z > 0.25f ? (szM.x / szM.z) : topY;
            float dhdx = Mathf.Clamp((hxP - hxM) / 0.024f, -1.2f, 1.2f);
            float dhdz = Mathf.Clamp((hzP - hzM) / 0.024f, -1.2f, 1.2f);
            Vector3 nL = new Vector3(-dhdx, 1f, -dhdz).normalized;

            Vector3 pNewL = pL;
            pNewL.y += push;

            if (maxSpreadM > 1e-5f && spreadGain > 1e-5f)
            {
                float dxMid = pW.x - breastMidX;
                float sideFrac = Mathf.Clamp01(Mathf.Abs(dxMid) / 0.045f) * (dxMid >= 0f ? 1f : -1f);
                Vector3 prefDirL = new Vector3(sideFrac * 0.90f, 0f, 0f);
                Vector3 tangL = prefDirL - nL * Vector3.Dot(prefDirL, nL);
                float tLen = tangL.magnitude;
                if (tLen > 1e-4f)
                {
                    float spreadMag = maxSpreadM * (float)Math.Tanh((push * spreadGain) / maxSpreadM) * edgeW * mask;
                    pNewL += (tangL / tLen) * spreadMag;
                    float lu2 = (pNewL.x - b.x) * invSX;
                    float lv2 = (pNewL.z - b.y) * invSZ;
                    if (lu2 > 0f && lu2 < 1f && lv2 > 0f && lv2 < 1f)
                    {
                        Vector3 s2 = asset.SamplePremultipliedUV(lu2, lv2, frame0, frame1, frameFrac);
                        if (s2.z > 0.25f)
                        {
                            float topY2 = s2.x / s2.z;
                            float w2t = Mathf.Clamp01((s2.z - 0.25f) / 0.45f);
                            float w2 = w2t * w2t * (3f - 2f * w2t);
                            if (pNewL.y < topY2) pNewL.y = Mathf.Lerp(pNewL.y, topY2, mask * w2);
                        }
                    }
                }
            }

            if (normalBlendScale > 1e-4f && normalBlend > 1e-4f)
            {
                Vector3 nSurfW = localToWorld.MultiplyVector(nL).normalized;
                float c01 = Mathf.Clamp01(push / Mathf.Max(soft * 2.0f, 1e-4f));
                Vector3 nNew = Vector3.Lerp(nW, -nSurfW, c01 * Mathf.Clamp01(normalBlend) * edgeW * mask * Mathf.Clamp01(normalBlendScale));
                if (nNew.sqrMagnitude > 1e-8f) nW = nNew.normalized;
            }

            return localToWorld.MultiplyPoint3x4(pNewL);
        }

        public static float EvaluateBodyCapSDF(Vector3 p, Vector4[] capA, Vector4[] capB, int capCount, float smoothK)
        {
            float d = 1e4f;
            float k = Mathf.Max(smoothK, 1e-4f);
            for (int i = 0; i < capCount; i++)
            {
                Vector3 a = new Vector3(capA[i].x, capA[i].y, capA[i].z);
                Vector3 b = new Vector3(capB[i].x, capB[i].y, capB[i].z);
                float r = capB[i].w;
                Vector3 pa = p - a;
                Vector3 ba = b - a;
                float h = Mathf.Clamp01(Vector3.Dot(pa, ba) / Mathf.Max(Vector3.Dot(ba, ba), 1e-6f));
                float di = (pa - ba * h).magnitude - r;
                if (i == 0) d = di;
                else
                {
                    float s = Mathf.Clamp01(0.5f + 0.5f * (di - d) / k);
                    d = Mathf.Lerp(di, d, s) - k * s * (1f - s);
                }
            }
            return d;
        }

        public static Vector3 EvaluateBodyContourSquishWorld(
            Vector3 pW,
            Vector4[] capA,
            Vector4[] capB,
            int capCount,
            float softnessM,
            float smoothK,
            float maxSpreadM,
            float spreadGain,
            float breastMidX,
            out float outPushMeters)
        {
            outPushMeters = 0f;
            if (capCount <= 0 || capA == null || capB == null) return pW;
            float soft = Mathf.Max(softnessM, 0.004f);
            float k = Mathf.Max(smoothK, 0.005f);
            float d0 = EvaluateBodyCapSDF(pW, capA, capB, capCount, k);
            float pen = -d0;
            if (pen <= -soft) return pW;

            const float e = 0.0025f;
            Vector3 grad = new Vector3(
                EvaluateBodyCapSDF(pW + new Vector3(e, 0f, 0f), capA, capB, capCount, k) - EvaluateBodyCapSDF(pW - new Vector3(e, 0f, 0f), capA, capB, capCount, k),
                EvaluateBodyCapSDF(pW + new Vector3(0f, e, 0f), capA, capB, capCount, k) - EvaluateBodyCapSDF(pW - new Vector3(0f, e, 0f), capA, capB, capCount, k),
                EvaluateBodyCapSDF(pW + new Vector3(0f, 0f, e), capA, capB, capCount, k) - EvaluateBodyCapSDF(pW - new Vector3(0f, 0f, e), capA, capB, capCount, k));
            Vector3 N = grad.sqrMagnitude > 1e-10f ? grad.normalized : Vector3.back;

            float push = (pen >= soft) ? pen : ((pen + soft) * (pen + soft) / (4f * soft));
            if (push <= 1e-6f) return pW;
            outPushMeters = push;

            Vector3 pNew = pW + N * push;
            if (maxSpreadM > 1e-5f && spreadGain > 1e-5f)
            {
                float dxMid = pW.x - breastMidX;
                float sideFrac = Mathf.Clamp01(Mathf.Abs(dxMid) / 0.045f) * (dxMid >= 0f ? 1f : -1f);
                Vector3 prefDir = new Vector3(sideFrac * 0.88f, 0.30f, 0f);
                Vector3 tang = prefDir - N * Vector3.Dot(prefDir, N);
                float tLen = tang.magnitude;
                if (tLen > 1e-4f)
                {
                    float spreadMag = maxSpreadM * (float)System.Math.Tanh((push * spreadGain) / maxSpreadM);
                    pNew += (tang / tLen) * spreadMag;
                    float d2 = EvaluateBodyCapSDF(pNew, capA, capB, capCount, k);
                    if (d2 < 0f) pNew += N * (-d2);
                }
            }
            return pNew;
        }

        public void SetExternalUndersideSquishPlane(
            bool enabled,
            float planeY = 0.20f,
            float strength = 1.0f,
            float squishMaxMeters = 0.048f,
            float falloffMeters = 0.014f,
            float spreadBulge = 0.62f,
            float plateRadiusMeters = 0.24f,
            bool overrideHandSquish = false)
        {
            externalUndersideSquishEnabled = enabled;
            externalUndersidePlaneY = planeY;
            externalUndersideSquishStrength = Mathf.Clamp01(strength);
            externalUndersideSquishMaxMeters = Mathf.Clamp(squishMaxMeters, 0.010f, 0.080f);
            externalUndersideFalloffMeters = Mathf.Clamp(falloffMeters, 0.004f, 0.035f);
            externalUndersideSpreadBulge = Mathf.Clamp01(spreadBulge);
            externalUndersidePlateRadiusMeters = Mathf.Clamp(plateRadiusMeters, 0.08f, 0.35f);
            externalUndersideOverrideHands = enabled && overrideHandSquish;
        }

        [Header("External Two-Hand Single-Breast Grab (Dual-Palm GPZ_Squish + Soft Finger-Grip Dimples)")]
        public bool externalTwoHandGrabEnabled = false;
        public bool externalTwoHandGrabIsLeft = false;
        [Range(0f, 1f)] public float externalTwoHandGrabWeight = 1.0f;
        [Range(0f, 0.016f)] public float externalGrabSquishPressMeters = 0.0065f;
        [Range(0.020f, 0.080f)] public float externalGrabPlateRadiusMeters = 0.036f;
        [Range(0f, 1.0f)] public float externalGrabSpreadBulge = 0.50f;
        public bool externalGrabEnableFingerDimples = true;
        [Range(0f, 0.012f)] public float externalGrabFingerDepthMeters = 0.0028f;
        [Range(0.010f, 0.040f)] public float externalGrabFingerRadiusMeters = 0.018f;

        private bool _extGrabCalibrated;
        private bool _extGrabCalibratedIsLeft;
        private MilltinaNoBraBodyShape _extGrabCalibratedShape;
        private Vector3 _extGrabMoundCenterLocal;
        private Vector3 _extGrabOuterPalmLocal;
        private Vector3 _extGrabInnerPalmLocal;
        private readonly Vector3[] _extGrabFingerLocals = new Vector3[8];
        private bool _hasLiveExtContacts;
        private Vector3 _liveExtMoundW;
        private Vector3 _liveExtOuterPalmW;
        private Vector3 _liveExtOuterPalmInnerNrmW;
        private Vector3 _liveExtInnerPalmW;
        private Vector3 _liveExtInnerPalmInnerNrmW;
        private readonly List<Vector3> _liveExtFingerPtsW = new List<Vector3>(8);

        public void SetExternalTwoHandBreastGrab(bool enabled, bool isLeft = false, float weight = 1.0f, bool enableFingerDimples = true)
        {
            externalTwoHandGrabEnabled = enabled;
            externalTwoHandGrabIsLeft = isLeft;
            externalTwoHandGrabWeight = Mathf.Clamp01(weight);
            externalGrabEnableFingerDimples = enableFingerDimples;
            if (enabled)
            {
                CalibrateExternalBreastGrabPoints(isLeft, false);
            }
            else
            {
                ClearExternalTwoHandLiveContacts();
            }
        }

        public void SetExternalTwoHandLiveContacts(
            Vector3 moundWorld,
            Vector3 outerPalmWorld,
            Vector3 outerPalmInnerNormalWorld,
            Vector3 innerPalmWorld,
            Vector3 innerPalmInnerNormalWorld,
            IReadOnlyList<Vector3> backFingerPointsWorld)
        {
            _hasLiveExtContacts = true;
            _liveExtMoundW = moundWorld;
            _liveExtOuterPalmW = outerPalmWorld;
            _liveExtOuterPalmInnerNrmW = outerPalmInnerNormalWorld;
            _liveExtInnerPalmW = innerPalmWorld;
            _liveExtInnerPalmInnerNrmW = innerPalmInnerNormalWorld;
            _liveExtFingerPtsW.Clear();
            if (backFingerPointsWorld != null)
            {
                for (int i = 0; i < backFingerPointsWorld.Count && i < 8; i++)
                    _liveExtFingerPtsW.Add(backFingerPointsWorld[i]);
            }
        }

        public void ClearExternalTwoHandLiveContacts()
        {
            _hasLiveExtContacts = false;
            _liveExtFingerPtsW.Clear();
        }

        public bool TryGetExternalTwoHandLiveContacts(
            out Vector3 moundWorld,
            out Vector3 outerPalmWorld,
            out Vector3 outerPalmInnerNormalWorld,
            out Vector3 innerPalmWorld,
            out Vector3 innerPalmInnerNormalWorld,
            List<Vector3> outFingerPointsWorld)
        {
            moundWorld = _liveExtMoundW;
            outerPalmWorld = _liveExtOuterPalmW;
            outerPalmInnerNormalWorld = _liveExtOuterPalmInnerNrmW;
            innerPalmWorld = _liveExtInnerPalmW;
            innerPalmInnerNormalWorld = _liveExtInnerPalmInnerNrmW;
            if (outFingerPointsWorld != null)
            {
                outFingerPointsWorld.Clear();
                for (int i = 0; i < _liveExtFingerPtsW.Count; i++)
                    outFingerPointsWorld.Add(_liveExtFingerPtsW[i]);
            }
            return _hasLiveExtContacts;
        }

        // Diagnostics (readable by verification tools)
        public int LastActiveSelfTouchCount { get; private set; }
        public int LastActiveOtherTouchCount { get; private set; }
        public float LastSquishDistL { get; private set; }
        public float LastSquishDistR { get; private set; }
        public float LastDentDepthMeters { get; private set; }
        public float LastDentTipN { get; private set; }
        public bool LastDentActive { get; private set; }
        public bool LastRealDentActive { get; private set; }
        public bool HasLivePlugPose { get; private set; }
        public Vector3 LastPlugBaseWorld { get; private set; }
        public Vector3 LastPlugTipWorld { get; private set; }
        public Vector3 LastPlugAxisWorld { get; private set; } = Vector3.forward;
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

        // Calibrated nipple apex & outward normal in Breast_L / Breast_R local space
        private bool _nipplesCalibrated;
        private MilltinaNoBraBodyShape _nipplesCalibratedShape;
        private Vector3 _nippleLeftPosLocal;
        private Vector3 _nippleLeftOutNrmLocal = Vector3.forward;
        private Vector3 _nippleRightPosLocal;
        private Vector3 _nippleRightOutNrmLocal = Vector3.forward;

        // Shader property IDs (matched verbatim to GPZ custom.hlsl)
        private static readonly int IdTouchSelfMat = Shader.PropertyToID("_VRChatContact_Transforms_GPZ_TouchSelf");
        private static readonly int IdTouchSelfDat = Shader.PropertyToID("_VRChatContact_Data_GPZ_TouchSelf");
        private static readonly int IdTouchOtherMat = Shader.PropertyToID("_VRChatContact_Transforms_GPZ_Touch");
        private static readonly int IdTouchOtherDat = Shader.PropertyToID("_VRChatContact_Data_GPZ_Touch");
        private static readonly int IdSqCMat = Shader.PropertyToID("_VRChatContact_Transforms_GPZ_SqC");
        private static readonly int IdSqCDat = Shader.PropertyToID("_VRChatContact_Data_GPZ_SqC");
        private static readonly int IdSqHMat = Shader.PropertyToID("_VRChatContact_Transforms_GPZ_SqH");
        private static readonly int IdSqHDat = Shader.PropertyToID("_VRChatContact_Data_GPZ_SqH");
        private static readonly int IdRealMat = Shader.PropertyToID("_VRChatContact_Transforms_GPZ_Real");
        private static readonly int IdRealDat = Shader.PropertyToID("_VRChatContact_Data_GPZ_Real");

        private static readonly int IdRealEnable = Shader.PropertyToID("_GPZ_RealEnable");
        private static readonly int IdRealMode = Shader.PropertyToID("_GPZ_RealMode");
        private static readonly int IdRealPartB = Shader.PropertyToID("_GPZ_RealPartB");
        private static readonly int IdRealPartT = Shader.PropertyToID("_GPZ_RealPartT");
        private static readonly int IdRealPartH = Shader.PropertyToID("_GPZ_RealPartH");
        private static readonly int IdRealRadius = Shader.PropertyToID("_GPZ_RealRadius");
        private static readonly int IdRealMargin = Shader.PropertyToID("_GPZ_RealMargin");
        private static readonly int IdRealSoft = Shader.PropertyToID("_GPZ_RealSoft");
        private static readonly int IdRealDepth = Shader.PropertyToID("_GPZ_RealDepth");
        private static readonly int IdRealFade = Shader.PropertyToID("_GPZ_RealFade");
        private static readonly int IdRealFadeH = Shader.PropertyToID("_GPZ_RealFadeH");
        private static readonly int IdRealJet = Shader.PropertyToID("_GPZ_RealJet");
        private static readonly int IdRealFollow = Shader.PropertyToID("_GPZ_RealFollow");
        private static readonly int IdRealStick = Shader.PropertyToID("_GPZ_RealStick");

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
        private static readonly int IdBodyCapParams = Shader.PropertyToID("_GPZ_BodyCapParams");
        private static readonly int IdBodyCapSpread = Shader.PropertyToID("_GPZ_BodyCapSpread");
        private static readonly int IdBodyCapA = Shader.PropertyToID("_GPZ_BodyCapA");
        private static readonly int IdBodyCapB = Shader.PropertyToID("_GPZ_BodyCapB");
        private static readonly int IdHeightMapTex = Shader.PropertyToID("_GPZ_HeightMapTex");
        private static readonly int IdHeightMapParams = Shader.PropertyToID("_GPZ_HeightMapParams");
        private static readonly int IdHeightMapParams2 = Shader.PropertyToID("_GPZ_HeightMapParams2");
        private static readonly int IdHeightMapBounds = Shader.PropertyToID("_GPZ_HeightMapBounds");
        private static readonly int IdHeightMapTile = Shader.PropertyToID("_GPZ_HeightMapTile");
        private static readonly int IdHeightMapTile2 = Shader.PropertyToID("_GPZ_HeightMapTile2");
        private static readonly int IdHeightMapW2L = Shader.PropertyToID("_GPZ_HeightMapW2L");
        private static readonly int IdHeightMapL2W = Shader.PropertyToID("_GPZ_HeightMapL2W");

        private MaterialPropertyBlock _mpb;
        private MaterialPropertyBlock _outfitMpb;
        private readonly System.Collections.Generic.List<SkinnedMeshRenderer> _outfitHeightMapSmrs =
            new System.Collections.Generic.List<SkinnedMeshRenderer>(8);
        private bool _outfitHeightMapWasActive;
        private readonly Matrix4x4[] _touchSelfMats = new Matrix4x4[9];
        private readonly Vector4[] _touchSelfData = new Vector4[9];
        private readonly Matrix4x4[] _touchOtherMats = new Matrix4x4[9];
        private readonly Vector4[] _touchOtherData = new Vector4[9];
        private readonly Matrix4x4[] _sqCMats = new Matrix4x4[9];
        private readonly Vector4[] _sqCData = new Vector4[9];
        private readonly Matrix4x4[] _sqHMats = new Matrix4x4[9];
        private readonly Vector4[] _sqHData = new Vector4[9];
        private readonly Matrix4x4[] _realMats = new Matrix4x4[9];
        private readonly Vector4[] _realData = new Vector4[9];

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
            _outfitHeightMapSmrs.Clear();
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (smr == null || smr == bodySkinnedMesh) continue;
                string n = smr.name;
                if (string.Equals(n, "Lunabelle_Maid_Top", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "Lunabelle_Apron_Top", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "Lunabelle_NameCard", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "NutsBunny_Body", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "MhWitch_Bikini", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, "LiliaMare_Bikini_Top", StringComparison.OrdinalIgnoreCase))
                {
                    _outfitHeightMapSmrs.Add(smr);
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
            if (_outfitMpb == null) _outfitMpb = new MaterialPropertyBlock();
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
            if (externalTwoHandGrabEnabled)
            {
                CalibrateExternalBreastGrabPoints(externalTwoHandGrabIsLeft, true);
            }
            if (activeSocketMode == CleavageSocketMode.NippleRight || activeSocketMode == CleavageSocketMode.NippleLeft)
            {
                CalibrateNippleSockets(true);
            }
        }

        /// <summary>
        /// Calibrates exact Left &amp; Right nipple apex positions and outward normals directly from Milltina's
        /// live baked breast mesh in Breast_L / Breast_R bone local space (works across Cow0 / Cow100 / PlusXL).
        /// </summary>
        public void CalibrateNippleSockets(bool force = false)
        {
            if (softBody == null || softBody.chestBone == null || softBody.breastLeft == null || softBody.breastRight == null)
                return;
            if (_nipplesCalibrated && !force && _nipplesCalibratedShape == softBody.bodyShape)
                return;

            Transform chest = softBody.chestBone;
            Transform bL = softBody.breastLeft;
            Transform bR = softBody.breastRight;
            float len = Mathf.Max(0.10f, softBody.rigTuning.springLength);
            Vector3 fallbackLW = bL.position + chest.forward * (len * 0.72f);
            Vector3 fallbackRW = bR.position + chest.forward * (len * 0.72f);
            Vector3 nipLW = fallbackLW, nipRW = fallbackRW;
            Vector3 nrmLW = chest.forward, nrmRW = chest.forward;

            if (bodySkinnedMesh != null && bodySkinnedMesh.sharedMesh != null)
            {
                var mesh = bodySkinnedMesh.sharedMesh;
                var bones = bodySkinnedMesh.bones;
                var bws = mesh.boneWeights;
                var setL = new HashSet<int>();
                var setR = new HashSet<int>();
                var tL = new HashSet<Transform>(bL.GetComponentsInChildren<Transform>(true));
                var tR = new HashSet<Transform>(bR.GetComponentsInChildren<Transform>(true));
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] == null) continue;
                    if (tL.Contains(bones[bi])) setL.Add(bi);
                    else if (tR.Contains(bones[bi])) setR.Add(bi);
                }

                var tmpBake = new Mesh();
                bool prevOff = bodySkinnedMesh.updateWhenOffscreen;
                bool prevForce = bodySkinnedMesh.forceMatrixRecalculationPerRender;
                bodySkinnedMesh.updateWhenOffscreen = true;
                bodySkinnedMesh.forceMatrixRecalculationPerRender = true;
                bodySkinnedMesh.BakeMesh(tmpBake);
                bodySkinnedMesh.updateWhenOffscreen = prevOff;
                bodySkinnedMesh.forceMatrixRecalculationPerRender = prevForce;
                tmpBake.RecalculateNormals();

                var verts = tmpBake.vertices;
                var norms = tmpBake.normals;
                var l2w = bodySkinnedMesh.transform.localToWorldMatrix;

                // Prefer exact anatomical nipple vertices from (No bra)Nipple_ON blendshape deltas
                // so the calibrated socket aligns to the true nipple center rather than a single drifted +Z vertex.
                int nipBsIdx = -1;
                for (int bsi = 0; bsi < mesh.blendShapeCount; bsi++)
                {
                    string bsName = mesh.GetBlendShapeName(bsi);
                    if (string.Equals(bsName, "(No bra)Nipple_ON", StringComparison.OrdinalIgnoreCase))
                    {
                        nipBsIdx = bsi;
                        break;
                    }
                    if (nipBsIdx < 0 && bsName.IndexOf("Nipple_ON", StringComparison.OrdinalIgnoreCase) >= 0)
                        nipBsIdx = bsi;
                }

                bool usedNippleBsL = false, usedNippleBsR = false;
                if (nipBsIdx >= 0)
                {
                    var dv = new Vector3[mesh.vertexCount];
                    mesh.GetBlendShapeFrameVertices(nipBsIdx, 0, dv, null, null);
                    var nipIdxL = new List<int>(256);
                    var nipIdxR = new List<int>(256);
                    float maxCzL = float.MinValue, maxCzR = float.MinValue;
                    for (int i = 0; i < verts.Length && i < bws.Length && i < dv.Length; i++)
                    {
                        if (dv[i].sqrMagnitude <= 1e-8f) continue;
                        var bw = bws[i];
                        float wL = (setL.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (setL.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                 + (setL.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (setL.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wR = (setR.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (setR.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                 + (setR.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (setR.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wL >= 0.35f && wR < 0.05f)
                        {
                            nipIdxL.Add(i);
                            float cz = chest.InverseTransformPoint(l2w.MultiplyPoint3x4(verts[i])).z;
                            if (cz > maxCzL) maxCzL = cz;
                        }
                        else if (wR >= 0.35f && wL < 0.05f)
                        {
                            nipIdxR.Add(i);
                            float cz = chest.InverseTransformPoint(l2w.MultiplyPoint3x4(verts[i])).z;
                            if (cz > maxCzR) maxCzR = cz;
                        }
                    }

                    if (nipIdxL.Count > 0)
                    {
                        Vector3 capSum = Vector3.zero, capNrm = Vector3.zero;
                        int capCnt = 0;
                        for (int k = 0; k < nipIdxL.Count; k++)
                        {
                            int vi = nipIdxL[k];
                            Vector3 wp = l2w.MultiplyPoint3x4(verts[vi]);
                            if (chest.InverseTransformPoint(wp).z >= maxCzL - 0.004f)
                            {
                                capSum += wp;
                                capNrm += l2w.MultiplyVector(norms[vi]).normalized;
                                capCnt++;
                            }
                        }
                        if (capCnt > 0)
                        {
                            nipLW = capSum / capCnt;
                            Vector3 avgN = capNrm.sqrMagnitude > 1e-6f ? capNrm.normalized : chest.forward;
                            nrmLW = Vector3.Slerp(chest.forward, avgN, 0.55f).normalized;
                            usedNippleBsL = true;
                        }
                    }
                    if (nipIdxR.Count > 0)
                    {
                        Vector3 capSum = Vector3.zero, capNrm = Vector3.zero;
                        int capCnt = 0;
                        for (int k = 0; k < nipIdxR.Count; k++)
                        {
                            int vi = nipIdxR[k];
                            Vector3 wp = l2w.MultiplyPoint3x4(verts[vi]);
                            if (chest.InverseTransformPoint(wp).z >= maxCzR - 0.004f)
                            {
                                capSum += wp;
                                capNrm += l2w.MultiplyVector(norms[vi]).normalized;
                                capCnt++;
                            }
                        }
                        if (capCnt > 0)
                        {
                            nipRW = capSum / capCnt;
                            Vector3 avgN = capNrm.sqrMagnitude > 1e-6f ? capNrm.normalized : chest.forward;
                            nrmRW = Vector3.Slerp(chest.forward, avgN, 0.55f).normalized;
                            usedNippleBsR = true;
                        }
                    }
                }

                if (!usedNippleBsL || !usedNippleBsR)
                {
                    float bestZL = -999f, bestZR = -999f;
                    int bestIdxL = -1, bestIdxR = -1;

                    for (int i = 0; i < verts.Length && i < bws.Length; i++)
                    {
                        var bw = bws[i];
                        float wL = (setL.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (setL.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                 + (setL.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (setL.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        float wR = (setR.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (setR.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                 + (setR.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (setR.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (!usedNippleBsL && wL >= 0.35f && wR < 0.05f)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(verts[i]);
                            float cz = chest.InverseTransformPoint(wp).z;
                            if (cz > bestZL) { bestZL = cz; bestIdxL = i; nipLW = wp; }
                        }
                        else if (!usedNippleBsR && wR >= 0.35f && wL < 0.05f)
                        {
                            Vector3 wp = l2w.MultiplyPoint3x4(verts[i]);
                            float cz = chest.InverseTransformPoint(wp).z;
                            if (cz > bestZR) { bestZR = cz; bestIdxR = i; nipRW = wp; }
                        }
                    }
                    if (!usedNippleBsL && bestIdxL >= 0)
                    {
                        Vector3 wn = l2w.MultiplyVector(norms[bestIdxL]).normalized;
                        nrmLW = Vector3.Slerp(chest.forward, wn, 0.55f).normalized;
                    }
                    if (!usedNippleBsR && bestIdxR >= 0)
                    {
                        Vector3 wn = l2w.MultiplyVector(norms[bestIdxR]).normalized;
                        nrmRW = Vector3.Slerp(chest.forward, wn, 0.55f).normalized;
                    }
                }
                DestroyImmediate(tmpBake);
            }

            // Anatomical nipple vertices on Milltina_body are weighted 100% to Breast_L / Breast_R (0% on tip bones),
            // so anchoring directly to bL / bR tracks the live skinned nipple center to <0.2mm across all 3 variants.
            _nippleLeftPosLocal = bL.InverseTransformPoint(nipLW);
            _nippleLeftOutNrmLocal = bL.InverseTransformDirection(nrmLW).normalized;
            _nippleRightPosLocal = bR.InverseTransformPoint(nipRW);
            _nippleRightOutNrmLocal = bR.InverseTransformDirection(nrmRW).normalized;
            _nipplesCalibrated = true;
            _nipplesCalibratedShape = softBody.bodyShape;
        }

        /// <summary>
        /// Computes the exact GPZ nipple plug pose (base, tip, insertion depth, and GPU-dented clearances)
        /// for a given normalized breast-forward phase u in [0, 1]:
        ///   - u = 0 (breast furthest BACK): plug tip stays safely inside the GPU-dented nipple (never exits breast!)
        ///   - u = 1 (breast furthest FORWARD): plug goes all the way in leaving nippleDeepestExposedFraction (~2%)
        ///     of the entire plug visibly protruding outside the GPU-dented areola contact ring!
        /// </summary>
        public void ComputeNipplePlugPoseForPhase(
            Vector3 liveNippleWorld,
            Vector3 liveInsertDirWorld,
            float forwardPhase01,
            out Vector3 plugBaseWorld,
            out Vector3 plugTipWorld,
            out float insertionDepthMeters,
            out float tipInsideGpuMeters,
            out float baseInsideGpuMeters)
        {
            float sizeScale = softBody != null
                ? Mathf.Clamp(softBody.rigTuning.collisionRadius / 0.068f, 0.85f, 1.35f)
                : 1.0f;
            float pLen = Mathf.Max(0.04f, nipplePlugLengthMeters);
            float pRad = Mathf.Max(0.006f, nipplePlugRadiusMeters);
            float maxGpuDent = nippleDentDepthMeters * sizeScale;
            float dentRad = Mathf.Max(0.005f, nippleDentRadiusMeters * sizeScale);
            // At u=0 (breast furthest back): tip embeds nippleMinTipEmbedMeters (scaled slightly for PlusXL's deeper GPU dent)
            float dMin = Mathf.Max(0.012f, nippleMinTipEmbedMeters * Mathf.Lerp(1.0f, 1.15f, Mathf.Clamp01((sizeScale - 1.0f) / 0.25f)));

            // Exact shader-consistent GPU dent at the actual breast-skin contact ring (r = pRad around plug shaft)
            // when plugBase sits x meters behind the un-dented CPU nipple tip:
            float EvalGpuDentAtRing(float baseBehindCpu)
            {
                float xPos = Mathf.Max(0f, baseBehindCpu);
                float dist = Mathf.Sqrt(pRad * pRad + xPos * xPos);
                float fall = Mathf.Pow(Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(1f - dist / dentRad)), dentShape);
                return maxGpuDent * fall;
            }

            // Solve exact x = dMax - pLen via binary search so exposedAtRing(x) == nippleDeepestExposedFraction * pLen (~2% = 1.6mm)!
            float targetExposedM = nippleDeepestExposedFraction * pLen;
            float lo = -pLen * 0.25f;
            float hi = maxGpuDent + nippleAreolaStepMeters + 0.025f;
            for (int it = 0; it < 24; it++)
            {
                float mid = 0.5f * (lo + hi);
                float exposed = (nippleAreolaStepMeters + EvalGpuDentAtRing(mid)) - mid;
                if (exposed > targetExposedM) lo = mid;
                else hi = mid;
            }
            float xDeep = 0.5f * (lo + hi);
            float dMax = Mathf.Clamp(pLen + xDeep, dMin + 0.01f, nippleDentReachMeters - 0.002f);

            float u = Mathf.Clamp01(forwardPhase01);
            insertionDepthMeters = Mathf.Lerp(dMin, dMax, u);
            Vector3 axis = liveInsertDirWorld.sqrMagnitude > 1e-6f ? liveInsertDirWorld.normalized : Vector3.back;
            plugTipWorld = liveNippleWorld + axis * insertionDepthMeters;
            plugBaseWorld = plugTipWorld - axis * pLen;

            float fadeIn = nippleDentFadeInMeters > 1e-4f ? Mathf.Clamp01(insertionDepthMeters / nippleDentFadeInMeters) : 1.0f;
            float basePastEntrance = insertionDepthMeters - pLen;
            float baseFallCenter = basePastEntrance > 0f
                ? Mathf.Pow(Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(1f - basePastEntrance / dentRad)), dentShape)
                : 1.0f;
            float gpuDentAtCenter = maxGpuDent * fadeIn * baseFallCenter;
            float gpuDentAtRing = EvalGpuDentAtRing(basePastEntrance) * fadeIn;
            tipInsideGpuMeters = insertionDepthMeters - gpuDentAtCenter;
            // Positive = base buried inside GPU-dented areola ring; Negative = base protruding outside by |baseInsideGpuMeters|!
            baseInsideGpuMeters = basePastEntrance - (nippleAreolaStepMeters + gpuDentAtRing);
        }

        /// <summary>
        /// Calibrates exact rest-pose mound center, outer-lower &amp; inner-lower palm cupping points, and 8 fingertip
        /// grip points directly on the target single-breast skinned mesh in breast-bone local space so both GPZ_Squish
        /// and GPZ_Touch track the live lifted/squeezed breast across Cow0 / Cow100 / PlusXL with zero bleed to the other breast.
        /// </summary>
        public void CalibrateExternalBreastGrabPoints(bool isLeft, bool force = false)
        {
            if (!_bonesCached || bodySkinnedMesh == null || softBody == null) CacheReferences();
            if (softBody == null || softBody.chestBone == null) return;
            Transform b = isLeft ? softBody.breastLeft : softBody.breastRight;
            Transform bOther = isLeft ? softBody.breastRight : softBody.breastLeft;
            if (b == null || bOther == null) return;

            if (_extGrabCalibrated && !force && _extGrabCalibratedIsLeft == isLeft && _extGrabCalibratedShape == softBody.bodyShape)
                return;

            Transform chest = softBody.chestBone;
            float outSign = isLeft ? -1f : 1f;
            float rad = Mathf.Max(0.045f, softBody.rigTuning.collisionRadius);
            float len = Mathf.Max(0.10f, softBody.rigTuning.springLength);

            Vector3 bPosChest = chest.InverseTransformPoint(b.position);
            Vector3 moundChest = bPosChest + new Vector3(outSign * rad * 0.12f, -rad * 0.12f, len * 0.34f);
            Vector3 outerChest = moundChest + new Vector3(outSign * 0.86f, -0.46f, -0.20f).normalized * rad;
            Vector3 innerChest = moundChest + new Vector3(-outSign * 0.84f, -0.48f, -0.24f).normalized * rad;

            // Strictly back-side ("奥側") finger directions (Z <= 0.05) so GPZ_Touch NEVER touches or breaks the front breast tip!
            Vector3[] fingerDirsChest =
            {
                new Vector3( outSign * 0.82f, +0.46f, -0.18f).normalized,
                new Vector3( outSign * 0.92f, +0.20f, -0.22f).normalized,
                new Vector3( outSign * 0.94f, -0.08f, -0.22f).normalized,
                new Vector3( outSign * 0.88f, -0.34f, -0.24f).normalized,
                new Vector3(-outSign * 0.78f, +0.48f, -0.20f).normalized,
                new Vector3(-outSign * 0.88f, +0.22f, -0.24f).normalized,
                new Vector3(-outSign * 0.90f, -0.06f, -0.24f).normalized,
                new Vector3(-outSign * 0.84f, -0.32f, -0.26f).normalized,
            };
            Vector3[] fingerPtsChest = new Vector3[8];
            for (int k = 0; k < 8; k++) fingerPtsChest[k] = moundChest + fingerDirsChest[k] * (rad * 0.96f);

            if (bodySkinnedMesh != null && bodySkinnedMesh.sharedMesh != null)
            {
                var mesh = bodySkinnedMesh.sharedMesh;
                var bones = bodySkinnedMesh.bones;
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
                bool prevOff = bodySkinnedMesh.updateWhenOffscreen;
                bool prevForce = bodySkinnedMesh.forceMatrixRecalculationPerRender;
                bodySkinnedMesh.updateWhenOffscreen = true;
                bodySkinnedMesh.forceMatrixRecalculationPerRender = true;
                bodySkinnedMesh.BakeMesh(tmpBake);
                bodySkinnedMesh.updateWhenOffscreen = prevOff;
                bodySkinnedMesh.forceMatrixRecalculationPerRender = prevForce;

                var verts = tmpBake.vertices;
                var l2w = bodySkinnedMesh.transform.localToWorldMatrix;
                var sideChestPts = new List<Vector3>(1024);
                Vector3 cMin = new Vector3(999f, 999f, 999f);
                Vector3 cMax = new Vector3(-999f, -999f, -999f);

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
                    if (wS < 0.35f || wO >= 0.05f) continue;

                    Vector3 cp = chest.InverseTransformPoint(l2w.MultiplyPoint3x4(verts[i]));
                    if (cp.x * outSign < 0.008f) continue;
                    sideChestPts.Add(cp);
                    cMin = Vector3.Min(cMin, cp);
                    cMax = Vector3.Max(cMax, cp);
                }
                UnityEngine.Object.DestroyImmediate(tmpBake);

                if (sideChestPts.Count >= 32)
                {
                    moundChest = new Vector3(
                        0.5f * (cMin.x + cMax.x),
                        0.5f * (cMin.y + cMax.y),
                        Mathf.Lerp(cMin.z, cMax.z, 0.34f));
                    float maxBackZ = cMax.z - Mathf.Max(0.036f, (cMax.z - cMin.z) * 0.36f);

                    Vector3 SampleSurfaceAlong(Vector3 dirChest, float minMidlineAbsX, float inwardEmbedM)
                    {
                        float bestProj = -999f;
                        Vector3 bestP = moundChest + dirChest * rad;
                        bool found = false;
                        for (int i = 0; i < sideChestPts.Count; i++)
                        {
                            Vector3 p = sideChestPts[i];
                            if (p.x * outSign < minMidlineAbsX || p.z > maxBackZ) continue;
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
                        return found ? (bestP - dirChest * inwardEmbedM) : (moundChest + dirChest * (rad - inwardEmbedM));
                    }

                    outerChest = SampleSurfaceAlong(new Vector3( outSign * 0.86f, -0.46f, -0.20f).normalized, 0.014f, 0.000f);
                    innerChest = SampleSurfaceAlong(new Vector3(-outSign * 0.84f, -0.48f, -0.24f).normalized, 0.014f, 0.000f);
                    for (int k = 0; k < 8; k++)
                    {
                        fingerPtsChest[k] = SampleSurfaceAlong(fingerDirsChest[k], 0.016f, 0.0010f);
                    }
                }
            }

            _extGrabMoundCenterLocal = b.InverseTransformPoint(chest.TransformPoint(moundChest));
            _extGrabOuterPalmLocal   = b.InverseTransformPoint(chest.TransformPoint(outerChest));
            _extGrabInnerPalmLocal   = b.InverseTransformPoint(chest.TransformPoint(innerChest));
            for (int k = 0; k < 8; k++)
            {
                _extGrabFingerLocals[k] = b.InverseTransformPoint(chest.TransformPoint(fingerPtsChest[k]));
            }
            _extGrabCalibrated = true;
            _extGrabCalibratedIsLeft = isLeft;
            _extGrabCalibratedShape = softBody.bodyShape;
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
            if (softBody == null || softBody.chestBone == null) return false;

            if (mode == CleavageSocketMode.NippleRight || mode == CleavageSocketMode.NippleLeft)
            {
                CalibrateNippleSockets(false);
                bool isLeftNip = mode == CleavageSocketMode.NippleLeft;
                Transform b = isLeftNip ? softBody.breastLeft : softBody.breastRight;
                if (b == null) return false;
                entranceWorld = b.TransformPoint(isLeftNip ? _nippleLeftPosLocal : _nippleRightPosLocal);
                Vector3 outNrmW = b.TransformDirection(isLeftNip ? _nippleLeftOutNrmLocal : _nippleRightOutNrmLocal).normalized;
                // Keep insertion axis smooth & aligned mostly horizontal/straight into the target breast
                insertDirWorld = (-outNrmW).normalized;
                return true;
            }

            if (!_socketsCalibrated) CalibrateCleavageSockets();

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

        private SkinnedMeshRenderer _shaderDetectedRenderer;

        private void UpdateShaderDetection()
        {
            if (bodySkinnedMesh == null)
            {
                IsUsingGPZShader = false;
                _shaderDetectedRenderer = null;
                return;
            }
            if (_shaderDetectedRenderer == bodySkinnedMesh) return;
            _shaderDetectedRenderer = bodySkinnedMesh;
            IsUsingGPZShader = false;
            foreach (var m in bodySkinnedMesh.sharedMaterials)
            {
                if (m != null && m.shader != null && m.shader.name.IndexOf("GPZ", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    IsUsingGPZShader = true;
                    if (useRealDentMode && (!m.IsKeywordEnabled("GPZ_REAL") || m.IsKeywordEnabled("GPZ_NO_REAL")))
                    {
                        Debug.LogWarning($"GPZOpenXRContactBridge: Material '{m.name}' does not have GPZ_REAL enabled (or has GPZ_NO_REAL active). Enable GPZ_REAL on the material asset; shared materials are never mutated at runtime.");
                    }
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
            if (_outfitMpb == null) _outfitMpb = new MaterialPropertyBlock();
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

            // 2. Populate GPZ_Touch (OpenXR VR player hands from SoftBodyContactSource.ActiveSources, or External Two-Hand Grab!)
            bool extGrabActive = externalTwoHandGrabEnabled && externalTwoHandGrabWeight > 0.02f && w <= 0.02f;
            float extW = extGrabActive ? Mathf.Clamp01(externalTwoHandGrabWeight) : 0f;
            Transform extBreast = externalTwoHandGrabIsLeft ? softBody.breastLeft : softBody.breastRight;
            if (extGrabActive)
            {
                CalibrateExternalBreastGrabPoints(externalTwoHandGrabIsLeft, false);
            }

            int otherCount = 0;
            if (enableTouchDent)
            {
                foreach (var src in SoftBodyContactSource.ActiveSources)
                {
                    if (src == null || !src.isActiveAndEnabled) continue;
                    if (otherCount >= 8) break;
                    PushTouchPoint(_touchOtherMats, _touchOtherData, ref otherCount, src.ContactWorldPosition);
                }
                if (extGrabActive && externalGrabEnableFingerDimples && extBreast != null)
                {
                    if (_hasLiveExtContacts)
                    {
                        for (int k = 0; k < _liveExtFingerPtsW.Count && otherCount < 8; k++)
                        {
                            PushTouchPoint(_touchOtherMats, _touchOtherData, ref otherCount, _liveExtFingerPtsW[k]);
                        }
                    }
                    else
                    {
                        for (int k = 0; k < 8 && otherCount < 8; k++)
                        {
                            PushTouchPoint(_touchOtherMats, _touchOtherData, ref otherCount, extBreast.TransformPoint(_extGrabFingerLocals[k]));
                        }
                    }
                }
            }
            FinalizeTouchArray(_touchOtherMats, _touchOtherData, otherCount, breastMidWorld);
            LastActiveOtherTouchCount = otherCount;

            // 3. Populate GPZ_Squish (Left contact -> SqC Ray A, Right contact -> SqH Ray B)
            float squishDistL = 1.0f;
            float squishDistR = 1.0f;
            float rayLen = 0.26f;
            float stopMin = 0.012f;
            bool frontWallActive = enablePalmSquishBulge && externalFrontWallSquishEnabled && !extGrabActive;
            bool undersidePlaneActive = !frontWallActive && enablePalmSquishBulge && externalUndersideSquishEnabled && !extGrabActive && (w <= 0.02f || externalUndersideOverrideHands);
            float activePlateRad = frontWallActive
                ? externalFrontWallPlateRadiusMeters
                : (undersidePlaneActive
                    ? externalUndersidePlateRadiusMeters
                    : (extGrabActive ? externalGrabPlateRadiusMeters : (isArmHug ? armPlateRadiusMeters : basePlateRadiusMeters)) * sizeScale);
            float activePressM = extGrabActive ? externalGrabSquishPressMeters : (isArmHug ? armSquishPressMeters : palmSquishPressMeters);
            float plateRad = activePlateRad;
            float farDepthA = 0.14f * sizeScale;
            float farDepthB = 0.14f * sizeScale;

            if (frontWallActive)
            {
                // External upright partner front-wall squish (dir = +Z toward partner, pushes breast front back along -Z
                // strictly flush to Z = externalFrontWallPlaneZ with natural lateral/vertical flesh spread bulge!).
                Vector3 planeOriginW = new Vector3(breastMidWorld.x, breastMidWorld.y, Mathf.Min(breastMidWorld.z, externalFrontWallPlaneZ - 0.05f));
                BuildSquishFrame(_sqCMats, _sqCData, planeOriginW, Vector3.forward);
                float stopPlane = Mathf.Clamp(externalFrontWallPlaneZ - planeOriginW.z, stopMin, rayLen);
                squishDistL = Mathf.Clamp01(stopPlane / rayLen);
                farDepthA = 0.32f;
                _sqHMats[8] = Matrix4x4.identity;
                _sqHData[8] = Vector4.zero;
                squishDistR = 1.0f;
            }
            else if (externalHeightMapEnabled && _extHeightMapAsset != null && _extHeightMapAsset.IsValid && _extHeightMapOverrideHands)
            {
                // Real-mesh 2D heightmap handles partner underside deformation without flattening over empty air;
                // suppress palm GPZ_Squish identically to legacy externalUndersideOverrideHands (GPZ_Touch keeps palm/finger dimples).
                _sqCMats[8] = Matrix4x4.identity;
                _sqCData[8] = Vector4.zero;
                _sqHMats[8] = Matrix4x4.identity;
                _sqHData[8] = Vector4.zero;
                squishDistL = 1.0f;
                squishDistR = 1.0f;
            }
            else if (undersidePlaneActive && externalUndersideOverrideHands)
            {
                // External partner support plane squish takes priority over palm squish when explicitly requested
                // (prevents breasts from penetrating supine partner's pelvis/belly while GPZ_Touch keeps palm/finger dimples).
                Vector3 planeOriginW = breastMidWorld;
                BuildSquishFrame(_sqCMats, _sqCData, planeOriginW, Vector3.down);
                float stopPlane = Mathf.Clamp(planeOriginW.y - externalUndersidePlaneY, stopMin, rayLen);
                squishDistL = Mathf.Clamp01(stopPlane / rayLen);
                farDepthA = 0.28f;
                _sqHMats[8] = Matrix4x4.identity;
                _sqHData[8] = Vector4.zero;
                squishDistR = 1.0f;
            }
            else if (enablePalmSquishBulge && w > 0.02f && handRig != null)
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
            else if (enablePalmSquishBulge && extGrabActive && extBreast != null)
            {
                // Dual-palm cupping on the deeper back flanks ("奥側") of the single grabbed breast:
                //   SqC (Ray A, +Z) = Outer-lower-back palm cupping inward & upward
                //   SqH (Ray B, -Z) = Inner-lower-back palm cupping outward & upward (tight farDepthB prevents opposite-breast bleed!)
                //   Strictly enforce non-positive Z component in Chest space so GPZ_Squish NEVER folds or clips the front breast tip!
                Transform ch = softBody.chestBone;
                Vector3 moundW = _hasLiveExtContacts ? _liveExtMoundW : extBreast.TransformPoint(_extGrabMoundCenterLocal);
                Vector3 outerSurfW = _hasLiveExtContacts ? _liveExtOuterPalmW : extBreast.TransformPoint(_extGrabOuterPalmLocal);
                Vector3 innerSurfW = _hasLiveExtContacts ? _liveExtInnerPalmW : extBreast.TransformPoint(_extGrabInnerPalmLocal);

                Vector3 dirOuterW = _hasLiveExtContacts && _liveExtOuterPalmInnerNrmW.sqrMagnitude > 1e-4f
                    ? -_liveExtOuterPalmInnerNrmW.normalized
                    : (outerSurfW - moundW).normalized;
                if (ch != null)
                {
                    Vector3 dc = ch.InverseTransformDirection(dirOuterW);
                    if (dc.z > -0.10f) { dc.z = -0.14f; dirOuterW = ch.TransformDirection(dc.normalized); }
                }
                // When live visible hands drive GPZ_Squish, stop EXACTLY flush at the inner palm skin (extraPress = 0mm!)
                // because the visible palm already nests softly (-4.5mm) into the un-squished CPU mesh -> 0.0mm flush GPU contact, ZERO air gap!
                float liveExtraPress = _hasLiveExtContacts ? 0.000f : (activePressM * extW);
                float distOuter = Vector3.Dot(outerSurfW - moundW, dirOuterW);
                if (distOuter > 0.015f)
                {
                    BuildSquishFrame(_sqCMats, _sqCData, moundW, dirOuterW);
                    float stopOuter = Mathf.Clamp(distOuter - liveExtraPress, stopMin, rayLen);
                    squishDistL = Mathf.Clamp01(stopOuter / rayLen);
                    farDepthA = Mathf.Clamp(distOuter + 0.024f * sizeScale, 0.055f, 0.13f * sizeScale);
                }

                Vector3 dirInnerW = _hasLiveExtContacts && _liveExtInnerPalmInnerNrmW.sqrMagnitude > 1e-4f
                    ? -_liveExtInnerPalmInnerNrmW.normalized
                    : (innerSurfW - moundW).normalized;
                if (ch != null)
                {
                    Vector3 dc = ch.InverseTransformDirection(dirInnerW);
                    if (dc.z > -0.10f) { dc.z = -0.14f; dirInnerW = ch.TransformDirection(dc.normalized); }
                }
                float distInner = Vector3.Dot(innerSurfW - moundW, dirInnerW);
                if (distInner > 0.015f)
                {
                    BuildSquishFrame(_sqHMats, _sqHData, moundW, -dirInnerW);
                    float stopInner = Mathf.Clamp(distInner - liveExtraPress, stopMin, rayLen);
                    squishDistR = Mathf.Clamp01(stopInner / rayLen);
                    farDepthB = Mathf.Clamp(distInner + 0.016f * sizeScale, 0.050f, 0.11f * sizeScale);
                }
            }
            else if (undersidePlaneActive)
            {
                // Single wide horizontal underside plane (SqC Ray A only, SqH disabled -> zero double-push at cleavage center!):
                // Origin right at breastMidWorld (keeps d ~ 12..18cm well inside farDepthA=0.28m so kDepth == 1.00 everywhere!).
                Vector3 planeOriginW = breastMidWorld;
                BuildSquishFrame(_sqCMats, _sqCData, planeOriginW, Vector3.down);
                float stopPlane = Mathf.Clamp(planeOriginW.y - externalUndersidePlaneY, stopMin, rayLen);
                squishDistL = Mathf.Clamp01(stopPlane / rayLen);
                farDepthA = 0.28f;
                _sqHMats[8] = Matrix4x4.identity;
                _sqHData[8] = Vector4.zero;
                squishDistR = 1.0f;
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

            // 4. Populate GPZ_Dent / GPZ_RealDent + GPZ_RodShadow from LIVE Moving Socket vs WORLD-FIXED Plug!
            //    Plug stays 100% fixed in world space (base -> tip along plugTransform.forward);
            //    insertion depth is determined purely by the relative motion of the cleavage socket!
            bool dentActive = false;
            bool realActive = false;
            float dentDepthM = 0f;
            float dentTipN = -1f;
            Vector3 originOS = Vector3.zero;
            Vector3 axisOS = Vector3.back;
            bool isVert = activeSocketMode == CleavageSocketMode.Vertical;
            bool isNipple = activeSocketMode == CleavageSocketMode.NippleRight || activeSocketMode == CleavageSocketMode.NippleLeft;
            float activePlugLen = isNipple ? nipplePlugLengthMeters : plugLengthMeters;
            if (worldPlugTransform != null && worldPlugTransform.gameObject.activeInHierarchy)
            {
                Vector3 fallbackAxisW = worldPlugTransform.forward.sqrMagnitude > 1e-6f ? worldPlugTransform.forward.normalized : Vector3.forward;
                HasLivePlugPose = true;
                LastPlugBaseWorld = worldPlugTransform.position;
                LastPlugAxisWorld = fallbackAxisW;
                LastPlugTipWorld = LastPlugBaseWorld + fallbackAxisW * activePlugLen;
            }
            else
            {
                HasLivePlugPose = false;
            }
            float activePlugRad = isNipple ? nipplePlugRadiusMeters : plugRadiusMeters;
            float activeDentReach = isNipple ? nippleDentReachMeters : dentReachMeters;
            float activeDentSegment = isNipple ? nipplePlugLengthMeters : dentSegmentMeters;
            float activeRodRad = isNipple ? nipplePlugRadiusMeters : rodRadiusMeters;
            float activeRodLen = isNipple ? nipplePlugLengthMeters : rodLengthMeters;
            float activeRodReach = isNipple ? Mathf.Max(nippleDentReachMeters + 0.02f, 0.14f) : rodReachMeters;

            if (enableCleavageDent && worldPlugTransform != null && worldPlugTransform.gameObject.activeInHierarchy &&
                GetLiveCleavageSocketWorld(activeSocketMode, out Vector3 socketWorld, out Vector3 insertDirWorld))
            {
                if (enableSoftPlugTilt)
                {
                    Vector3 toSock = socketWorld - worldPlugTransform.position;
                    if (toSock.sqrMagnitude > 1e-6f && Vector3.Dot(toSock, worldPlugTransform.forward) > 0.01f)
                    {
                        Quaternion desiredRot = Quaternion.LookRotation(toSock.normalized, Vector3.up);
                        worldPlugTransform.rotation = Quaternion.Slerp(worldPlugTransform.rotation, desiredRot, 0.25f);
                    }
                }

                Vector3 plugBaseW = worldPlugTransform.position;
                Vector3 plugAxisW = worldPlugTransform.forward.normalized;
                Vector3 plugTipW  = plugBaseW + plugAxisW * activePlugLen;
                HasLivePlugPose = true;
                LastPlugBaseWorld = plugBaseW;
                LastPlugAxisWorld = plugAxisW;
                LastPlugTipWorld = plugTipW;

                // Depth along the actual plug axis relative to the moving cleavage/nipple socket entrance!
                // Positive depth = plug tip has entered past the socket entrance into the breast!
                float depthAlongPlug = Vector3.Dot(plugTipW - socketWorld, plugAxisW);
                // Lateral offset check (only engage dent when plug is near the socket!)
                Vector3 closestOnPlug = plugBaseW + plugAxisW * Mathf.Clamp(Vector3.Dot(socketWorld - plugBaseW, plugAxisW), 0f, activePlugLen);
                float lateralDist = Vector3.Distance(socketWorld, closestOnPlug);

                if (useRealDentMode)
                {
                    if (lateralDist < 0.25f)
                    {
                        realActive = true;
                        dentActive = true;
                        dentDepthM = Mathf.Clamp(depthAlongPlug, 0f, activeDentReach);
                        dentTipN = dentDepthM / Mathf.Max(0.01f, activeDentReach);
                        BuildRealRodFrame(_realMats, _realData, plugBaseW, plugAxisW, activePlugLen, activePlugRad);

                        Vector3 entryOnPlugW = plugTipW - plugAxisW * dentDepthM;
                        Transform osSpace = bodySkinnedMesh.rootBone != null ? bodySkinnedMesh.rootBone : bodySkinnedMesh.transform;
                        Quaternion invOsRot = Quaternion.Inverse(osSpace.rotation);
                        originOS = invOsRot * (entryOnPlugW - osSpace.position);
                        axisOS   = (invOsRot * plugAxisW).normalized;
                    }
                }
                else if (depthAlongPlug > 0.001f && lateralDist < 0.14f)
                {
                    dentActive = true;
                    dentDepthM = Mathf.Clamp(depthAlongPlug, 0f, activeDentReach);
                    dentTipN = dentDepthM / Mathf.Max(0.01f, activeDentReach);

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
            if (!realActive)
            {
                _realMats[0] = Matrix4x4.identity;
                _realData[8] = Vector4.zero;
            }
            LastDentActive = dentActive;
            LastRealDentActive = realActive;
            LastDentDepthMeters = dentDepthM;
            LastDentTipN = dentTipN;

            // 5. Push everything cleanly via MaterialPropertyBlock (never mutates shared .mat assets!)
            bodySkinnedMesh.GetPropertyBlock(_mpb);
            _mpb.SetFloat(IdAvatarScale, 1.0f);
            _mpb.SetFloat(IdBaseScale, 1.0f);
            _mpb.SetFloat(IdSizeScale, 1.0f);

            // GPZ_Dent + GPZ_RealDent + GPZ_RodShadow
            _mpb.SetFloat(IdDentEnable, enableCleavageDent ? 1.0f : 0.0f);
            _mpb.SetFloat(IdDentOn, (dentActive && !realActive) ? 1.0f : 0.0f);
            _mpb.SetFloat(IdTipN, dentTipN);
            _mpb.SetFloat(IdReach, Mathf.Max(0.01f, activeDentReach));
            _mpb.SetVector(IdOrigin, new Vector4(originOS.x, originOS.y, originOS.z, 0f));
            _mpb.SetVector(IdAxis, new Vector4(axisOS.x, axisOS.y, axisOS.z, 0f));
            _mpb.SetFloat(IdSegment, activeDentSegment);
            float baseDentRad = _extDentOverrideEnabled ? _extDentRadiusMeters : (isNipple ? nippleDentRadiusMeters : (isVert ? verticalDentRadiusMeters : (isArmHug ? armNormalDentRadiusMeters : normalDentRadiusMeters)));
            float baseDentDep = _extDentOverrideEnabled ? _extDentDepthMeters  : (isNipple ? nippleDentDepthMeters  : (isVert ? verticalDentDepthMeters  : (isArmHug ? armNormalDentDepthMeters  : normalDentDepthMeters)));
            _mpb.SetFloat(IdDentRadius, baseDentRad * sizeScale);
            _mpb.SetFloat(IdDentDepth, baseDentDep * sizeScale);
            _mpb.SetFloat(IdDentShape, dentShape);
            _mpb.SetFloat(IdDentInside, dentInside);
            _mpb.SetFloat(IdDentSink, dentSinkMeters);
            _mpb.SetFloat(IdDentNormal, 1.0f);
            _mpb.SetFloat(IdDentNormalEps, 0.004f);
            _mpb.SetFloat(IdDentFadeIn, isNipple ? nippleDentFadeInMeters : dentFadeInMeters);

            _mpb.SetMatrixArray(IdRealMat, _realMats);
            _mpb.SetVectorArray(IdRealDat, _realData);
            _mpb.SetFloat(IdRealEnable, useRealDentMode ? 1.0f : 0.0f);
            _mpb.SetFloat(IdRealMode, realActive ? 1.0f : 0.0f);
            _mpb.SetFloat(IdRealPartB, realActive ? 1.0f : 0.0f);
            _mpb.SetFloat(IdRealPartT, 0.0f);
            _mpb.SetFloat(IdRealPartH, 0.0f);
            _mpb.SetFloat(IdRealRadius, EffectiveRealRadiusScale);
            _mpb.SetFloat(IdRealMargin, EffectiveRealMarginMeters);
            _mpb.SetFloat(IdRealSoft, EffectiveRealSoftnessMeters);
            _mpb.SetFloat(IdRealDepth, realMaxDepthMeters);
            _mpb.SetVector(IdRealFade, new Vector4(0.03f, 0.10f, realBreastFadeStartMeters, realBreastFadeEndMeters));
            _mpb.SetVector(IdRealFadeH, new Vector4(0.02f, 0.05f, 0.0f, 0.0f));
            _mpb.SetFloat(IdRealJet, 0.0f);
            _mpb.SetFloat(IdRealFollow, 0.0f);
            _mpb.SetFloat(IdRealStick, 0.0f);

            bool rodOn = enableRodShadow && (dentActive || realActive);
            _mpb.SetFloat(IdRodEnable, rodOn ? 1.0f : 0.0f);
            _mpb.SetFloat(IdRodIntensity, rodCastIntensity);
            _mpb.SetFloat(IdRodAO, rodContactAO);
            _mpb.SetFloat(IdRodRadius, activeRodRad);
            _mpb.SetFloat(IdRodSoft, rodSoftnessMeters);
            _mpb.SetFloat(IdRodLength, activeRodLen);
            _mpb.SetFloat(IdRodReach, activeRodReach);

            // GPZ_Touch
            _mpb.SetMatrixArray(IdTouchSelfMat, _touchSelfMats);
            _mpb.SetVectorArray(IdTouchSelfDat, _touchSelfData);
            _mpb.SetMatrixArray(IdTouchOtherMat, _touchOtherMats);
            _mpb.SetVectorArray(IdTouchOtherDat, _touchOtherData);

            bool anyTouch = enableTouchDent && (selfCount > 0 || otherCount > 0);
            float activeTouchDepth = extGrabActive ? externalGrabFingerDepthMeters : (isArmHug ? armTouchDepthMeters : touchDepthMeters);
            float activeTouchRad = extGrabActive ? externalGrabFingerRadiusMeters : (isArmHug ? armTouchRadiusMeters : touchRadiusMeters);
            float touchWeight = extGrabActive ? extW : Mathf.Max(w, otherCount > 0 ? 1.0f : 0.0f);
            _mpb.SetFloat(IdTouchEnable, anyTouch ? 1.0f : 0.0f);
            _mpb.SetFloat(IdTouchDepth, activeTouchDepth * touchWeight);
            _mpb.SetFloat(IdTouchRadius, activeTouchRad * sizeScale);
            _mpb.SetFloat(IdTouchNormalEps, touchNormalEpsMeters);
            _mpb.SetFloat(IdTouchRange, touchRangeMeters);

            // GPZ_Squish
            _mpb.SetMatrixArray(IdSqCMat, _sqCMats);
            _mpb.SetVectorArray(IdSqCDat, _sqCData);
            _mpb.SetMatrixArray(IdSqHMat, _sqHMats);
            _mpb.SetVectorArray(IdSqHDat, _sqHData);

            bool squishOn = enablePalmSquishBulge && (w > 0.02f || extGrabActive || undersidePlaneActive || frontWallActive);
            float activeSqMax = frontWallActive
                ? externalFrontWallSquishMaxMeters
                : (undersidePlaneActive
                    ? externalUndersideSquishMaxMeters
                    : (extGrabActive ? 0.036f : (isArmHug ? EffectiveArmSquishMaxMeters : squishMaxMeters)));
            float activeSqFall = frontWallActive
                ? externalFrontWallFalloffMeters
                : (undersidePlaneActive
                    ? externalUndersideFalloffMeters
                    : (extGrabActive ? 0.018f : (isArmHug ? armSquishFalloffMeters : squishFalloffMeters)));
            float activeSqSpread = frontWallActive
                ? externalFrontWallSpreadBulge
                : (undersidePlaneActive
                    ? externalUndersideSpreadBulge
                    : (extGrabActive ? externalGrabSpreadBulge : (isArmHug ? armSquishSpreadBulge : squishSpreadBulge)));
            float activeSqStrength = frontWallActive
                ? externalFrontWallSquishStrength
                : (undersidePlaneActive ? externalUndersideSquishStrength : squishStrength);
            float activeSqWeight = (frontWallActive || undersidePlaneActive) ? 1.0f : (extGrabActive ? extW : w);
            _mpb.SetFloat(IdSquishEnable, squishOn ? 1.0f : 0.0f);
            _mpb.SetFloat(IdSquishUnit, 1.0f);
            _mpb.SetFloat(IdSquishMode, 0.0f);
            _mpb.SetFloat(IdSquishStrength, activeSqStrength * activeSqWeight);
            _mpb.SetFloat(IdSquishMax, (frontWallActive || undersidePlaneActive) ? activeSqMax : (activeSqMax * sizeScale));
            _mpb.SetFloat(IdSquishFalloff, (frontWallActive || undersidePlaneActive) ? activeSqFall : (activeSqFall * sizeScale));
            _mpb.SetFloat(IdSquishSpread, activeSqSpread);
            _mpb.SetFloat(IdSquishBias, 0.0f);
            _mpb.SetFloat(IdSquishLayer, 0.0f);
            _mpb.SetFloat(IdSquishShade, squishShadeDepthMeters);
            _mpb.SetColor(IdSquishShadeColor, squishShadeColor);

            _mpb.SetFloat(IdSquishDist, squishDistL);
            _mpb.SetFloat(IdSquishDistB, squishDistR);
            _mpb.SetFloat(IdSquishDistD, 1.0f);
            _mpb.SetVector(IdSquishRay, new Vector4(rayLen, stopMin, plateRad, squishOn ? 1.0f : 0.0f));
            _mpb.SetVector(IdSquishRayB, new Vector4(rayLen, stopMin, plateRad, (squishOn && !undersidePlaneActive && !frontWallActive) ? 1.0f : 0.0f));
            _mpb.SetVector(IdSquishRayD, new Vector4(0.25f, 0.0f, 0.2f, 0.0f));
            _mpb.SetVector(IdSquishLocal, new Vector4(0f, 0f, 0f, farDepthA));
            _mpb.SetVector(IdSquishLocalB, new Vector4(0f, 0f, 0f, farDepthB));
            _mpb.SetVector(IdSquishLocalD, new Vector4(0f, 0f, 0f, 0.14f));

            if (externalBodyContourEnabled && _extBodyCapCount > 0)
            {
                _mpb.SetVector(IdBodyCapParams, new Vector4(_extBodyCapCount, _extBodySoftnessM, _extBodySmoothK, _extBodyMaxSpreadM));
                _mpb.SetVector(IdBodyCapSpread, new Vector4(_extBodySpreadGain, _extBodyNormalBlend, _extBodyShadeDepthM, breastMidWorld.x));
                _mpb.SetVectorArray(IdBodyCapA, _extBodyCapA);
                _mpb.SetVectorArray(IdBodyCapB, _extBodyCapB);
            }
            else
            {
                _mpb.SetVector(IdBodyCapParams, Vector4.zero);
                _mpb.SetVector(IdBodyCapSpread, Vector4.zero);
            }

            if (ResolveEffectiveHeightMap(
                out PartnerHeightMapAsset effHmAsset,
                out Matrix4x4 effHmW2L,
                out Matrix4x4 effHmL2W,
                out int effHmF0,
                out int effHmF1,
                out float effHmFrac,
                out float effHmSoftM,
                out float effHmMaxSpreadM,
                out float effHmSpreadGain,
                out float effHmNormalBlend,
                out float effHmShadeDepthM))
            {
                Texture2D hTex = effHmAsset.heightMapTexture;
                Vector4 hb = effHmAsset.boundsXZ;
                Vector4 hmParams = new Vector4(1f, effHmSoftM, effHmMaxSpreadM, effHmSpreadGain);
                Vector4 hmBounds = new Vector4(hb.x, hb.y, 1f / Mathf.Max(hb.z, 1e-4f), 1f / Mathf.Max(hb.w, 1e-4f));
                Vector4 hmTile = new Vector4(effHmAsset.gridCols, effHmAsset.gridRows, effHmF0, effHmF1);
                Vector4 hmTile2 = new Vector4(effHmFrac, 1f / Mathf.Max(hTex.width, 1), 1f / Mathf.Max(hTex.height, 1), 0f);

                bool anyOutfitTopActive = false;
                for (int oi = 0; oi < _outfitHeightMapSmrs.Count; oi++)
                {
                    var osmr = _outfitHeightMapSmrs[oi];
                    if (osmr != null && osmr.enabled && osmr.gameObject.activeInHierarchy)
                    {
                        anyOutfitTopActive = true;
                        break;
                    }
                }

                // Dual-offset lockstep when wearing a breast-covering top (Lunabelle / Nuts Bunny):
                //   - Cloth conforms to partner surface +0.5mm (0mm partner penetration)
                //   - Skin conforms to partner surface +3.2mm (2.7mm cleanly inside cloth: 0mm poke-through & 0mm gap!)
                // When naked / Default outfit, skin stays at exact 0.0mm (100% bit-identical to baseline).
                Matrix4x4 bodyW2L = effHmW2L;
                Matrix4x4 bodyL2W = effHmL2W;
                if (anyOutfitTopActive)
                {
                    const float bodyLayerOffsetM = 0.0032f;
                    const float clothLayerOffsetM = 0.0005f;
                    bodyW2L = Matrix4x4.Translate(new Vector3(0f, -bodyLayerOffsetM, 0f)) * effHmW2L;
                    bodyL2W = effHmL2W * Matrix4x4.Translate(new Vector3(0f, +bodyLayerOffsetM, 0f));

                    Matrix4x4 clothW2L = Matrix4x4.Translate(new Vector3(0f, -clothLayerOffsetM, 0f)) * effHmW2L;
                    Matrix4x4 clothL2W = effHmL2W * Matrix4x4.Translate(new Vector3(0f, +clothLayerOffsetM, 0f));

                    if (_outfitMpb == null) _outfitMpb = new MaterialPropertyBlock();
                    _outfitMpb.Clear();
                    _outfitMpb.SetFloat(IdDentEnable, 0f);
                    _outfitMpb.SetFloat(IdDentOn, 0f);
                    _outfitMpb.SetFloat(IdRealEnable, 0f);
                    _outfitMpb.SetFloat(IdRodEnable, 0f);
                    _outfitMpb.SetFloat(IdTouchEnable, 0f);
                    _outfitMpb.SetFloat(IdSquishEnable, 0f);
                    _outfitMpb.SetVector(IdBodyCapParams, Vector4.zero);
                    _outfitMpb.SetVector(IdBodyCapSpread, Vector4.zero);
                    _outfitMpb.SetTexture(IdHeightMapTex, hTex);
                    _outfitMpb.SetVector(IdHeightMapParams, hmParams);
                    // Zero shade depth on cloth (y = 0) so white/black outfit materials never receive dark skin shadow tint
                    _outfitMpb.SetVector(IdHeightMapParams2, new Vector4(effHmNormalBlend, 0f, breastMidWorld.x, 0f));
                    _outfitMpb.SetVector(IdHeightMapBounds, hmBounds);
                    _outfitMpb.SetVector(IdHeightMapTile, hmTile);
                    _outfitMpb.SetVector(IdHeightMapTile2, hmTile2);
                    _outfitMpb.SetMatrix(IdHeightMapW2L, clothW2L);
                    _outfitMpb.SetMatrix(IdHeightMapL2W, clothL2W);

                    for (int oi = 0; oi < _outfitHeightMapSmrs.Count; oi++)
                    {
                        var osmr = _outfitHeightMapSmrs[oi];
                        if (osmr != null && osmr.enabled && osmr.gameObject.activeInHierarchy)
                            osmr.SetPropertyBlock(_outfitMpb);
                    }
                    _outfitHeightMapWasActive = true;
                }
                else if (_outfitHeightMapWasActive)
                {
                    ClearOutfitHeightMapPropertyBlocks();
                }

                _mpb.SetTexture(IdHeightMapTex, hTex);
                _mpb.SetVector(IdHeightMapParams, hmParams);
                _mpb.SetVector(IdHeightMapParams2, new Vector4(effHmNormalBlend, effHmShadeDepthM, breastMidWorld.x, 0f));
                _mpb.SetVector(IdHeightMapBounds, hmBounds);
                _mpb.SetVector(IdHeightMapTile, hmTile);
                _mpb.SetVector(IdHeightMapTile2, hmTile2);
                _mpb.SetMatrix(IdHeightMapW2L, bodyW2L);
                _mpb.SetMatrix(IdHeightMapL2W, bodyL2W);

                _deformSnap.hasHeightMap = true;
                _deformSnap.hmAsset = effHmAsset;
                _deformSnap.hmBodyW2L = bodyW2L;
                _deformSnap.hmBodyL2W = bodyL2W;
                _deformSnap.hmF0 = effHmF0;
                _deformSnap.hmF1 = effHmF1;
                _deformSnap.hmFrac = effHmFrac;
                _deformSnap.hmSoftM = effHmSoftM;
                _deformSnap.hmMaxSpreadM = effHmMaxSpreadM;
                _deformSnap.hmSpreadGain = effHmSpreadGain;
                _deformSnap.hmNormalBlend = effHmNormalBlend;
            }
            else
            {
                _mpb.SetVector(IdHeightMapParams, Vector4.zero);
                if (_outfitHeightMapWasActive)
                    ClearOutfitHeightMapPropertyBlocks();
                _deformSnap.hasHeightMap = false;
                _deformSnap.hmAsset = null;
            }

            // Snapshot exact live GPU deformation state for zero-GC 1:1 CPU mirrors (e.g., PlayableCumEffectController!)
            _deformSnap.valid = IsUsingGPZShader;
            _deformSnap.breastMidX = breastMidWorld.x;
            _deformSnap.dentOn = enableCleavageDent && dentActive && !realActive;
            if (_deformSnap.dentOn)
            {
                Transform osSp = bodySkinnedMesh.rootBone != null ? bodySkinnedMesh.rootBone : bodySkinnedMesh.transform;
                _deformSnap.dentOsPos = osSp.position;
                _deformSnap.dentOsRot = osSp.rotation;
                _deformSnap.dentOriginOS = originOS;
                _deformSnap.dentAxisOS = axisOS;
                _deformSnap.dentReach = Mathf.Max(0.01f, activeDentReach);
                _deformSnap.dentTipN = dentTipN;
                _deformSnap.dentSegment = activeDentSegment;
                _deformSnap.dentRadius = baseDentRad * sizeScale;
                _deformSnap.dentDepth = baseDentDep * sizeScale;
                _deformSnap.dentShape = dentShape;
                _deformSnap.dentInside = dentInside;
                _deformSnap.dentSink = dentSinkMeters;
                _deformSnap.dentFadeIn = isNipple ? nippleDentFadeInMeters : dentFadeInMeters;
            }
            _deformSnap.realDentOn = useRealDentMode && realActive;
            if (_deformSnap.realDentOn)
            {
                _deformSnap.realBaseW = LastPlugBaseWorld;
                _deformSnap.realAxisW = LastPlugAxisWorld;
                _deformSnap.realLen = activePlugLen;
                _deformSnap.realRad = activePlugRad;
                _deformSnap.realRadScale = EffectiveRealRadiusScale;
                _deformSnap.realMargin = EffectiveRealMarginMeters;
                _deformSnap.realSoft = EffectiveRealSoftnessMeters;
                _deformSnap.realMaxDepth = realMaxDepthMeters;
                _deformSnap.realFadeStart = realBreastFadeStartMeters;
                _deformSnap.realFadeEnd = realBreastFadeEndMeters;
            }
            _deformSnap.squishOn = squishOn;
            _deformSnap.squishRayAOn = squishOn && squishDistL < 0.999f;
            _deformSnap.squishRayBOn = squishOn && !undersidePlaneActive && !frontWallActive && squishDistR < 0.999f;
            if (squishOn)
            {
                _deformSnap.squishStrength = activeSqStrength * activeSqWeight;
                _deformSnap.squishMax = (frontWallActive || undersidePlaneActive) ? activeSqMax : (activeSqMax * sizeScale);
                _deformSnap.squishFalloff = (frontWallActive || undersidePlaneActive) ? activeSqFall : (activeSqFall * sizeScale);
                _deformSnap.squishSpread = activeSqSpread;
                _deformSnap.squishRayLen = rayLen;
                _deformSnap.squishStopMin = stopMin;
                _deformSnap.squishPlateRad = plateRad;
                _deformSnap.squishDistL = squishDistL;
                _deformSnap.squishDistR = squishDistR;
                _deformSnap.squishFarDepthA = farDepthA;
                _deformSnap.squishFarDepthB = farDepthB;
                _deformSnap.sqCMat = _sqCMats[8];
                _deformSnap.sqHMat = _sqHMats[8];
            }
            _deformSnap.bodyCapCount = (externalBodyContourEnabled && _extBodyCapCount > 0) ? _extBodyCapCount : 0;
            _deformSnap.touchOn = anyTouch && (activeTouchDepth * touchWeight) > 1e-6f;
            if (_deformSnap.touchOn)
            {
                _deformSnap.touchDepth = activeTouchDepth * touchWeight;
                _deformSnap.touchRadius = activeTouchRad * sizeScale;
                _deformSnap.touchRange = touchRangeMeters;
                _deformSnap.touchNormalEps = touchNormalEpsMeters;
                _deformSnap.touchOtherCount = otherCount;
                _deformSnap.touchSelfCount = selfCount;
                _deformSnap.touchReceiverCenter = breastMidWorld;
            }
            _deformSnap.anyActive = _deformSnap.dentOn || _deformSnap.realDentOn || _deformSnap.squishOn
                || _deformSnap.bodyCapCount > 0 || _deformSnap.hasHeightMap || _deformSnap.touchOn;

            bodySkinnedMesh.SetPropertyBlock(_mpb);
        }

        private void ClearOutfitHeightMapPropertyBlocks()
        {
            if (_outfitMpb == null) _outfitMpb = new MaterialPropertyBlock();
            _outfitMpb.Clear();
            _outfitMpb.SetFloat(IdDentEnable, 0f);
            _outfitMpb.SetFloat(IdDentOn, 0f);
            _outfitMpb.SetFloat(IdRealEnable, 0f);
            _outfitMpb.SetFloat(IdRodEnable, 0f);
            _outfitMpb.SetFloat(IdTouchEnable, 0f);
            _outfitMpb.SetFloat(IdSquishEnable, 0f);
            _outfitMpb.SetVector(IdBodyCapParams, Vector4.zero);
            _outfitMpb.SetVector(IdHeightMapParams, Vector4.zero);
            for (int oi = 0; oi < _outfitHeightMapSmrs.Count; oi++)
            {
                var osmr = _outfitHeightMapSmrs[oi];
                if (osmr != null) osmr.SetPropertyBlock(_outfitMpb);
            }
            _outfitHeightMapWasActive = false;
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

        private static void BuildRealRodFrame(Matrix4x4[] mats, Vector4[] data, Vector3 baseWorld, Vector3 axisWorld, float lengthMeters, float radiusMeters)
        {
            Vector3 zDir = axisWorld.sqrMagnitude > 1e-6f ? axisWorld.normalized : Vector3.up;
            Vector3 refUp = Mathf.Abs(Vector3.Dot(zDir, Vector3.up)) < 0.95f ? Vector3.up : Vector3.right;
            Vector3 xDir = Vector3.Cross(refUp, zDir).normalized;
            Vector3 yDir = Vector3.Cross(zDir, xDir).normalized;
            float r = Mathf.Max(0.002f, radiusMeters);
            float l = Mathf.Max(0.01f, lengthMeters);

            Matrix4x4 m = Matrix4x4.identity;
            m.SetColumn(0, new Vector4(xDir.x * r, xDir.y * r, xDir.z * r, 0f));
            m.SetColumn(1, new Vector4(yDir.x * r, yDir.y * r, yDir.z * r, 0f));
            m.SetColumn(2, new Vector4(zDir.x * l, zDir.y * l, zDir.z * l, 0f));
            m.SetColumn(3, new Vector4(baseWorld.x, baseWorld.y, baseWorld.z, 1f));
            mats[0] = m;
            data[8] = new Vector4(0f, IntBitsToFloat(1), 0f, 0f);
        }

        /// <summary>
        /// Exact CPU mirror of GPZ_RealAmount() in custom_insert.hlsl (for Verify-First numeric diagnostics).
        /// </summary>
        public float EvaluateRealDentPushMeters(Vector3 worldPos, Vector3 worldNormal, Vector3 plugBaseW, Vector3 plugAxisW, float plugLen, float plugRad)
        {
            Vector3 dir = plugAxisW.sqrMagnitude > 1e-6f ? plugAxisW.normalized : Vector3.up;
            float cl = Mathf.Min(plugLen, 1.0f);
            float R = Mathf.Max(Mathf.Min(plugRad, 0.12f) * realRadiusScale, 1e-4f);
            Vector3 b = plugBaseW;
            Vector3 tip = b + dir * cl;
            Vector3 a = tip - dir * Mathf.Min(R, cl * 0.5f);
            Vector3 ab = b - a;
            float invAB2 = 1.0f / Mathf.Max(ab.sqrMagnitude, 1e-8f);
            Vector3 d = worldPos - (a + ab * Mathf.Clamp01(Vector3.Dot(worldPos - a, ab) * invAB2));

            float h = Vector3.Dot(worldNormal, d);
            float l = Mathf.Sqrt(Mathf.Max(d.sqrMagnitude - h * h, 0f));
            float Rm = R + realMarginMeters;
            float Re = Rm + realSoftnessMeters;
            float x = Mathf.Clamp01(l / Mathf.Max(Re, 1e-5f));
            float g = 1.0f - x * x;
            g *= g;
            float D = Mathf.Max(realMaxDepthMeters, 1e-5f);
            float kSmooth = D * 0.25f;
            float SoftMin(float va, float vb, float vk)
            {
                float hh = Mathf.Clamp01(0.5f + 0.5f * (vb - va) / Mathf.Max(vk, 1e-6f));
                return Mathf.Lerp(vb, va, hh) - vk * hh * (1.0f - hh);
            }
            float push = h > 0f
                ? SoftMin(h + Rm, D, kSmooth) * g
                : SoftMin(Mathf.Max(h + Rm * g, 0f), D, kSmooth);
            push = Mathf.Max(push, 0f);

            float fs = realBreastFadeStartMeters;
            float fe = Mathf.Max(realBreastFadeEndMeters, fs + 1e-3f);
            float ft = Mathf.Clamp01((h - fs) / (fe - fs));
            float fadeSmooth = ft * ft * (3f - 2f * ft);
            push *= (1.0f - fadeSmooth);

            Vector3 ax = ab * Mathf.Sqrt(invAB2);
            float far = Vector3.Dot(d, ax) * Vector3.Dot(ax, worldNormal) / Mathf.Max(d.magnitude, 1e-6f);
            float tFar = Mathf.Clamp01((far - 0.35f) / 0.35f);
            float sFar = tFar * tFar * (3f - 2f * tFar);
            float tH = Mathf.Clamp01(h / Mathf.Max(Rm, 1e-5f));
            float sH = tH * tH * (3f - 2f * tH);
            push *= (1.0f - sFar * sH);
            return push;
        }

        private struct BodyDeformSnapshot
        {
            public bool valid;
            public bool anyActive;
            public float breastMidX;

            public bool dentOn;
            public Vector3 dentOsPos;
            public Quaternion dentOsRot;
            public Vector3 dentOriginOS;
            public Vector3 dentAxisOS;
            public float dentReach;
            public float dentTipN;
            public float dentSegment;
            public float dentRadius;
            public float dentDepth;
            public float dentShape;
            public float dentInside;
            public float dentSink;
            public float dentFadeIn;

            public bool realDentOn;
            public Vector3 realBaseW;
            public Vector3 realAxisW;
            public float realLen;
            public float realRad;
            public float realRadScale;
            public float realMargin;
            public float realSoft;
            public float realMaxDepth;
            public float realFadeStart;
            public float realFadeEnd;

            public bool squishOn;
            public bool squishRayAOn;
            public bool squishRayBOn;
            public float squishStrength;
            public float squishMax;
            public float squishFalloff;
            public float squishSpread;
            public float squishRayLen;
            public float squishStopMin;
            public float squishPlateRad;
            public float squishDistL;
            public float squishDistR;
            public float squishFarDepthA;
            public float squishFarDepthB;
            public Matrix4x4 sqCMat;
            public Matrix4x4 sqHMat;

            public int bodyCapCount;

            public bool hasHeightMap;
            public PartnerHeightMapAsset hmAsset;
            public Matrix4x4 hmBodyW2L;
            public Matrix4x4 hmBodyL2W;
            public int hmF0;
            public int hmF1;
            public float hmFrac;
            public float hmSoftM;
            public float hmMaxSpreadM;
            public float hmSpreadGain;
            public float hmNormalBlend;

            public bool touchOn;
            public float touchDepth;
            public float touchRadius;
            public float touchRange;
            public float touchNormalEps;
            public int touchOtherCount;
            public int touchSelfCount;
            public Vector3 touchReceiverCenter;
        }

        private BodyDeformSnapshot _deformSnap;

        public bool HasActiveBodyDeformation => _deformSnap.valid && _deformSnap.anyActive;

        /// <summary>
        /// Exact 1:1 zero-GC CPU mirror of the 6-stage GPZ_VERTEX_OS GPU deformation pipeline in custom_insert.hlsl:
        ///   GPZ_Dent -> GPZ_RealDent -> GPZ_Squish -> GPZ_BodyContourSquish -> GPZ_HeightMapSquish -> GPZ_Touch.
        /// Keeps attached viscous liquid puddles and 3D drip rivulets 0.00mm flush on Milltina's breasts during ANY GPU dent/squish!
        /// </summary>
        public void EvaluateBodyVertexDeformationWorld(
            ref Vector3 pW,
            ref Vector3 nW,
            float maskR,
            float maskB,
            float touchMaskR)
        {
            if (!_deformSnap.valid || !_deformSnap.anyActive)
                return;
            if (maskR <= 0.001f && maskB <= 0.001f && touchMaskR <= 0.001f)
                return;

            // 1. GPZ_Dent (legacy non-real dent fallback)
            if (_deformSnap.dentOn && maskR > 0.001f)
            {
                float fadeIn = _deformSnap.dentFadeIn > 0f
                    ? Mathf.Clamp01(_deformSnap.dentReach * _deformSnap.dentTipN / _deformSnap.dentFadeIn)
                    : 1f;
                if (fadeIn > 0f)
                {
                    Quaternion invR = Quaternion.Inverse(_deformSnap.dentOsRot);
                    Vector3 pM = invR * (pW - _deformSnap.dentOsPos);
                    Vector3 nOS = (invR * nW).normalized;
                    Vector3 a = _deformSnap.dentOriginOS + _deformSnap.dentAxisOS * (_deformSnap.dentReach * _deformSnap.dentTipN);
                    Vector3 ab = -_deformSnap.dentAxisOS * _deformSnap.dentSegment;
                    float invAB2 = 1f / Mathf.Max(ab.sqrMagnitude, 1e-8f);
                    float R = Mathf.Max(_deformSnap.dentRadius, 1e-4f);
                    float reach = R + Mathf.Abs(_deformSnap.dentSink);
                    Vector3 v = pM - (a + ab * Mathf.Clamp01(Vector3.Dot(pM - a, ab) * invAB2));
                    if (v.sqrMagnitude <= reach * reach)
                    {
                        float invRad = 1f / R;
                        float c = EvalDentCapsuleStrength(pM, nOS, a, ab, invAB2, invRad, _deformSnap.dentSink, _deformSnap.dentShape, _deformSnap.dentInside);
                        if (c > 1e-6f)
                        {
                            float k = maskR * fadeIn * _deformSnap.dentDepth;
                            Vector3 offOS = -nOS * (c * k);
                            Vector3 t = AnyTangent(nOS);
                            Vector3 bt = Vector3.Cross(nOS, t);
                            const float e = 0.004f;
                            Vector3 pT = pM + t * e;
                            Vector3 pB = pM + bt * e;
                            Vector3 oT = -nOS * (EvalDentCapsuleStrength(pT, nOS, a, ab, invAB2, invRad, _deformSnap.dentSink, _deformSnap.dentShape, _deformSnap.dentInside) * k);
                            Vector3 oB = -nOS * (EvalDentCapsuleStrength(pB, nOS, a, ab, invAB2, invRad, _deformSnap.dentSink, _deformSnap.dentShape, _deformSnap.dentInside) * k);
                            Vector3 p0 = pM + offOS;
                            Vector3 nn = Vector3.Cross((pT + oT) - p0, (pB + oB) - p0);
                            if (nn.sqrMagnitude > 1e-10f)
                            {
                                nn.Normalize();
                                if (Vector3.Dot(nn, nOS) < 0f) nn = -nn;
                                nW = (_deformSnap.dentOsRot * nn).normalized;
                            }
                            pW = _deformSnap.dentOsPos + _deformSnap.dentOsRot * p0;
                        }
                    }
                }
            }

            // 2. GPZ_RealDent (primary live plug cleavage denting — exact match to custom_insert.hlsl L312-380)
            if (_deformSnap.realDentOn && maskB > 0.001f)
            {
                Vector3 dir = _deformSnap.realAxisW.sqrMagnitude > 1e-6f ? _deformSnap.realAxisW.normalized : Vector3.up;
                float cl = Mathf.Min(_deformSnap.realLen, 1.0f);
                float R = Mathf.Max(Mathf.Min(_deformSnap.realRad, 0.12f) * _deformSnap.realRadScale, 1e-4f);
                Vector3 b = _deformSnap.realBaseW;
                Vector3 tip = b + dir * cl;
                Vector3 a = tip - dir * Mathf.Min(R, cl * 0.5f);
                Vector3 ab = b - a;
                float invAB2 = 1f / Mathf.Max(ab.sqrMagnitude, 1e-8f);
                float Rm = R + _deformSnap.realMargin;
                float Re = Rm + _deformSnap.realSoft;
                float feMax = Mathf.Max(_deformSnap.realFadeStart, _deformSnap.realFadeEnd) + 1e-3f;
                Vector3 vCheck = pW - (a + ab * Mathf.Clamp01(Vector3.Dot(pW - a, ab) * invAB2));
                if (vCheck.sqrMagnitude <= (Re * Re + feMax * feMax))
                {
                    float k = EvalRealDentAmount(pW, nW, a, ab, invAB2, Rm, Re) * maskB;
                    if (k > 1e-6f)
                    {
                        Vector3 t = AnyTangent(nW);
                        Vector3 bt = Vector3.Cross(nW, t);
                        const float e = 0.004f;
                        Vector3 pT = pW + t * e;
                        Vector3 pB = pW + bt * e;
                        float kT = EvalRealDentAmount(pT, nW, a, ab, invAB2, Rm, Re) * maskB;
                        float kB = EvalRealDentAmount(pB, nW, a, ab, invAB2, Rm, Re) * maskB;
                        Vector3 p0 = pW - nW * k;
                        Vector3 nn = Vector3.Cross((pT - nW * kT) - p0, (pB - nW * kB) - p0);
                        if (nn.sqrMagnitude > 1e-10f)
                        {
                            nn.Normalize();
                            if (Vector3.Dot(nn, nW) < 0f) nn = -nn;
                            nW = nn;
                        }
                        pW = p0;
                    }
                }
            }

            // 3. GPZ_Squish (palm / forearm / front-wall / underside plate squish — exact match to custom_insert.hlsl L669-838)
            if (_deformSnap.squishOn && maskR > 0.001f)
            {
                if (_deformSnap.squishRayAOn)
                    ApplySquishRay(ref pW, ref nW, maskR, in _deformSnap.sqCMat, +1f, _deformSnap.squishDistL, _deformSnap.squishFarDepthA);
                if (_deformSnap.squishRayBOn)
                    ApplySquishRay(ref pW, ref nW, maskR, in _deformSnap.sqHMat, -1f, _deformSnap.squishDistR, _deformSnap.squishFarDepthB);
            }

            // 4. GPZ_BodyContourSquish (8-capsule smooth-min partner body wrap — exact match to custom_insert.hlsl L840-926)
            if (_deformSnap.bodyCapCount > 0 && maskR > 0.001f)
            {
                float soft = Mathf.Max(_extBodySoftnessM, 0.004f);
                float smoothK = Mathf.Max(_extBodySmoothK, 0.005f);
                float aabbPad = soft + smoothK + 0.005f;
                if (pW.x >= _extBodyAabbMin.x - aabbPad && pW.x <= _extBodyAabbMax.x + aabbPad &&
                    pW.y >= _extBodyAabbMin.y - aabbPad && pW.y <= _extBodyAabbMax.y + aabbPad &&
                    pW.z >= _extBodyAabbMin.z - aabbPad && pW.z <= _extBodyAabbMax.z + aabbPad)
                {
                    int capCount = _deformSnap.bodyCapCount;
                    float d0 = EvaluateBodyCapSDF(pW, _extBodyCapA, _extBodyCapB, capCount, smoothK);
                    float pen = -d0;
                    if (pen > -soft)
                    {
                        const float e = 0.0025f;
                        Vector3 grad = new Vector3(
                            EvaluateBodyCapSDF(pW + new Vector3(e, 0f, 0f), _extBodyCapA, _extBodyCapB, capCount, smoothK) -
                            EvaluateBodyCapSDF(pW - new Vector3(e, 0f, 0f), _extBodyCapA, _extBodyCapB, capCount, smoothK),
                            EvaluateBodyCapSDF(pW + new Vector3(0f, e, 0f), _extBodyCapA, _extBodyCapB, capCount, smoothK) -
                            EvaluateBodyCapSDF(pW - new Vector3(0f, e, 0f), _extBodyCapA, _extBodyCapB, capCount, smoothK),
                            EvaluateBodyCapSDF(pW + new Vector3(0f, 0f, e), _extBodyCapA, _extBodyCapB, capCount, smoothK) -
                            EvaluateBodyCapSDF(pW - new Vector3(0f, 0f, e), _extBodyCapA, _extBodyCapB, capCount, smoothK));
                        Vector3 N = grad.sqrMagnitude > 1e-10f ? grad.normalized : Vector3.back;
                        float smoothPen = (pen >= soft) ? pen : ((pen + soft) * (pen + soft) / (4f * soft));
                        float push = smoothPen * maskR;
                        if (push > 1e-6f)
                        {
                            Vector3 pNew = pW + N * push;
                            float maxSpread = Mathf.Max(_extBodyMaxSpreadM, 0f);
                            if (maxSpread > 1e-5f && _extBodySpreadGain > 1e-5f)
                            {
                                float dxMid = pW.x - _deformSnap.breastMidX;
                                float sideFrac = Mathf.Clamp01(Mathf.Abs(dxMid) / 0.045f) * (dxMid >= 0f ? 1f : -1f);
                                Vector3 prefDir = new Vector3(sideFrac * 0.88f, 0.30f, 0f);
                                Vector3 tang = prefDir - N * Vector3.Dot(prefDir, N);
                                float tLen = tang.magnitude;
                                if (tLen > 1e-4f)
                                {
                                    float spreadMag = maxSpread * (float)Math.Tanh((push * _extBodySpreadGain) / maxSpread) * maskR;
                                    pNew += (tang / tLen) * spreadMag;
                                    float d2 = EvaluateBodyCapSDF(pNew, _extBodyCapA, _extBodyCapB, capCount, smoothK);
                                    if (d2 < 0f) pNew += N * (-d2 * maskR);
                                }
                            }
                            pW = pNew;
                            float contact01 = Mathf.Clamp01(push / Mathf.Max(soft * 1.6f, 1e-4f));
                            Vector3 nBlend = Vector3.Lerp(nW, -N, contact01 * Mathf.Clamp01(_extBodyNormalBlend) * maskR);
                            if (nBlend.sqrMagnitude > 1e-8f) nW = nBlend.normalized;
                        }
                    }
                }
            }

            // 5. GPZ_HeightMapSquish (2D real-mesh partner heightmap squish — exact match to custom_insert.hlsl L954-1042)
            if (_deformSnap.hasHeightMap && _deformSnap.hmAsset != null && maskR > 0.001f)
            {
                pW = EvaluateHeightMapSquishWorld(
                    pW, ref nW,
                    _deformSnap.hmAsset,
                    _deformSnap.hmBodyW2L,
                    _deformSnap.hmBodyL2W,
                    _deformSnap.hmF0,
                    _deformSnap.hmF1,
                    _deformSnap.hmFrac,
                    _deformSnap.hmSoftM,
                    _deformSnap.hmMaxSpreadM,
                    _deformSnap.hmSpreadGain,
                    _deformSnap.hmNormalBlend,
                    1.0f,
                    _deformSnap.breastMidX,
                    out _,
                    maskR);
            }

            // 6. GPZ_Touch (self fingers + VR player hands poking breasts — exact match to custom_insert.hlsl L1082-1148)
            if (_deformSnap.touchOn && touchMaskR > 0.001f)
            {
                int nO = _deformSnap.touchOtherCount;
                int nS = _deformSnap.touchSelfCount;
                int count = nO + nS;
                if (count > 0)
                {
                    float reach = _deformSnap.touchRange + _deformSnap.touchRadius;
                    if ((pW - _deformSnap.touchReceiverCenter).sqrMagnitude <= reach * reach)
                    {
                        float off0 = EvalTouchOffset(pW, nW, nO, nS) * touchMaskR;
                        if (Mathf.Abs(off0) > 1e-6f)
                        {
                            float e = Mathf.Max(_deformSnap.touchNormalEps, 1e-4f);
                            Vector3 t = AnyTangent(nW);
                            Vector3 bt = Vector3.Cross(nW, t);
                            float offT = EvalTouchOffset(pW + t * e, nW, nO, nS) * touchMaskR;
                            float offB = EvalTouchOffset(pW + bt * e, nW, nO, nS) * touchMaskR;
                            Vector3 q0 = pW + nW * off0;
                            Vector3 nn = Vector3.Cross((pW + t * e + nW * offT) - q0, (pW + bt * e + nW * offB) - q0);
                            if (nn.sqrMagnitude > 1e-10f)
                            {
                                nn.Normalize();
                                if (Vector3.Dot(nn, nW) < 0f) nn = -nn;
                                nW = nn;
                            }
                            pW = q0;
                        }
                    }
                }
            }
        }

        private static float SmoothStep01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / Mathf.Max(edge1 - edge0, 1e-6f));
            return t * t * (3f - 2f * t);
        }

        private static Vector3 AnyTangent(Vector3 n)
        {
            Vector3 a = Mathf.Abs(n.y) < 0.99f ? Vector3.up : Vector3.right;
            return Vector3.Cross(a, n).normalized;
        }

        private static float EvalDentCapsuleStrength(Vector3 p, Vector3 n, Vector3 a, Vector3 ab, float invAB2, float invR, float sink, float shape, float insideFactor)
        {
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) * invAB2);
            Vector3 d = p - (a + ab * t + n * sink);
            float dist = d.magnitude;
            float s = SmoothStep01(0f, 1f, Mathf.Clamp01(1f - dist * invR));
            float fall = Mathf.Pow(s, shape);
            float inside = Mathf.Lerp(insideFactor, 1f, Mathf.Clamp01(Vector3.Dot(n, d) / Mathf.Max(dist, 1e-6f)));
            return fall * inside;
        }

        private float EvalRealDentAmount(Vector3 pW, Vector3 nW, Vector3 a, Vector3 ab, float invAB2, float Rm, float Re)
        {
            Vector3 d = pW - (a + ab * Mathf.Clamp01(Vector3.Dot(pW - a, ab) * invAB2));
            float h = Vector3.Dot(nW, d);
            float l = Mathf.Sqrt(Mathf.Max(d.sqrMagnitude - h * h, 0f));
            float x = Mathf.Clamp01(l / Mathf.Max(Re, 1e-5f));
            float g = 1f - x * x;
            g *= g;
            float D = Mathf.Max(_deformSnap.realMaxDepth, 1e-5f);
            float kSmooth = D * 0.25f;
            float push;
            if (h > 0f)
            {
                float va = h + Rm;
                float hh = Mathf.Clamp01(0.5f + 0.5f * (D - va) / Mathf.Max(kSmooth, 1e-6f));
                push = (Mathf.Lerp(D, va, hh) - kSmooth * hh * (1f - hh)) * g;
            }
            else
            {
                float va = Mathf.Max(h + Rm * g, 0f);
                float hh = Mathf.Clamp01(0.5f + 0.5f * (D - va) / Mathf.Max(kSmooth, 1e-6f));
                push = Mathf.Lerp(D, va, hh) - kSmooth * hh * (1f - hh);
            }
            push = Mathf.Max(push, 0f);
            float fs = _deformSnap.realFadeStart;
            float fe = Mathf.Max(_deformSnap.realFadeEnd, fs + 1e-3f);
            push *= (1f - SmoothStep01(fs, fe, h));

            Vector3 ax = ab * Mathf.Sqrt(invAB2);
            float far = Vector3.Dot(d, ax) * Vector3.Dot(ax, nW) / Mathf.Max(d.magnitude, 1e-6f);
            push *= (1f - SmoothStep01(0.35f, 0.70f, far) * SmoothStep01(0f, Rm, h));
            return push;
        }

        private void ApplySquishRay(ref Vector3 pW, ref Vector3 nW, float maskR, in Matrix4x4 frameMat, float dirSignZ, float ratio, float farDepth)
        {
            Vector3 o = new Vector3(frameMat.m03, frameMat.m13, frameMat.m23);
            Vector3 zCol = new Vector3(frameMat.m02, frameMat.m12, frameMat.m22);
            float u = Mathf.Max(zCol.magnitude, 1e-5f);
            Vector3 D = (zCol * dirSignZ) / u;
            Vector3 v = pW - o;
            float d = Vector3.Dot(v, D);
            float over = d - Mathf.Max(ratio * _deformSnap.squishRayLen, _deformSnap.squishStopMin) * u;
            float fall = Mathf.Max(_deformSnap.squishFalloff * u, 0f);
            if (over <= -fall) return;

            Vector3 lat = v - D * d;
            float r = lat.magnitude;
            float size = Mathf.Max(_deformSnap.squishPlateRad * u, 1e-4f);
            float w = 1f - SmoothStep01(size * 0.7f, size, r);
            if (w <= 0f) return;

            float depth = Mathf.Max(farDepth * u, 1e-4f);
            float k = Mathf.Clamp01(_deformSnap.squishStrength) * w * maskR;
            k *= (1f - SmoothStep01(depth, depth * 1.25f, d));
            if (k <= 0f) return;
            float limit = Mathf.Max(_deformSnap.squishMax * u, 1e-5f);
            k *= (1f - SmoothStep01(limit, limit * 1.5f, over));
            if (k <= 0f) return;

            float s;
            if (fall <= 1e-5f) s = Mathf.Max(over, 0f);
            else
            {
                float h = Mathf.Clamp01(0.5f + 0.5f * over / fall);
                s = over * h + fall * h * (1f - h);
            }
            float push = Mathf.Min(s * k, limit);
            if (push <= 1e-6f) return;

            Vector3 off = -D * push;
            if (r > 1e-5f)
                off += (lat / r) * (push * _deformSnap.squishSpread * Mathf.Clamp01(r / (size * 0.3f)));

            Vector3 nNew = Vector3.Lerp(nW, D, Mathf.Clamp01(0.5f + 0.5f * over / Mathf.Max(fall, 1e-4f)) * k);
            if (nNew.sqrMagnitude > 1e-8f) nW = nNew.normalized;
            pW += off;
        }

        private float EvalTouchOffset(Vector3 pW, Vector3 nW, int nO, int nS)
        {
            float rad = Mathf.Max(_deformSnap.touchRadius, 1e-4f);
            float depth = Mathf.Max(_deformSnap.touchDepth, 0f);
            float keep = 1f;
            int total = nO + nS;
            for (int j = 0; j < total; j++)
            {
                bool isOther = j < nO;
                int idx = isOther ? j : (j - nO);
                Matrix4x4 m = isOther ? _touchOtherMats[idx] : _touchSelfMats[idx];
                Vector3 c = new Vector3(m.m03, m.m13, m.m23);
                Vector3 v = pW - c;
                float d = v.magnitude;
                if (d >= rad) continue;
                float fall = SmoothStep01(0f, 1f, 1f - d / rad);
                fall *= Mathf.Sqrt(fall);
                float inside = Mathf.Lerp(0.8f, 1f, Mathf.Clamp01(Vector3.Dot(nW, v) / Mathf.Max(d, 1e-6f)));
                keep *= (1f - fall * inside);
            }
            return -depth * (1f - keep);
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
