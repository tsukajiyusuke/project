using System;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Commercial OpenXR C# runtime bridge for GPZ/lilToon shaders (ZERO VRChat SDK dependency!).
    /// Feeds live world-space contact transforms and palm-plane squish frames into GPZ's MaterialPropertyBlock
    /// arrays every frame (works identically in PlayMode/OpenXR AND Batchmode Preview Recording):
    ///
    ///   1. GPZ_Squish (Left palm -> SqC ray, Right palm -> SqH ray):
    ///      Flattens breast underside cleanly onto the supporting palms + pushes displaced flesh
    ///      outward/upward via _GPZ_SquishSpread ("肉盛り") + adds soft palm-contact shading!
    ///   2. GPZ_Touch (Up to 8 self-hand palm/finger points + up to 8 OpenXR VR player hand points):
    ///      Creates local soft-flesh dimples ("もっちり凹み") + fragment pixel-normal recalculation!
    ///   3. Extensible for future GPZ features (GPZ_Dent, GPZ_Occ, GPZ_Uzumore, GPZ_Light, GPZ_Rod).
    /// </summary>
    [DefaultExecutionOrder(12600)]
    public class GPZOpenXRContactBridge : MonoBehaviour
    {
        [Header("References")]
        public SkinnedMeshRenderer bodySkinnedMesh;
        public Animator animator;
        public SoftBodyBreastController softBody;
        public SelfHandBreastRigController handRig;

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

        // Diagnostics (readable by verification tools)
        public int LastActiveSelfTouchCount { get; private set; }
        public int LastActiveOtherTouchCount { get; private set; }
        public float LastSquishDistL { get; private set; }
        public float LastSquishDistR { get; private set; }
        public bool IsUsingGPZShader { get; private set; }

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

            // 1. Populate GPZ_TouchSelf with 8 FINGER-ONLY pads (matches GPZ native 4+4 finger spec;
            //    no palm center point here so GPZ_Touch NEVER double-stacks an extra pit on top of GPZ_Squish!)
            int selfCount = 0;
            if (enableTouchDent && w > 0.02f && handRig != null)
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

            // 3. Populate GPZ_Squish (Left palm -> SqC Ray A, Right palm -> SqH Ray B)
            //    Creates true underside flattening + outward/upward flesh bulge ("肉盛り") + soft contact shadow!
            float squishDistL = 1.0f;
            float squishDistR = 1.0f;
            float rayLen = 0.26f;
            float stopMin = 0.012f;
            float plateRad = basePlateRadiusMeters * sizeScale;
            float farDepth = 0.14f * sizeScale;

            if (enablePalmSquishBulge && w > 0.02f && handRig != null)
            {
                Vector3 palmL = handRig.GetLeftPalmWorldPosition();
                Vector3 palmNrmL = handRig.GetLeftPalmInnerNormalWorld();
                Vector3 palmR = handRig.GetRightPalmWorldPosition();
                Vector3 palmNrmR = handRig.GetRightPalmInnerNormalWorld();

                // Left breast mound center -> push direction D_L = -palmNrmL (from breast center toward supporting palm!)
                Vector3 centerL = EstimateBreastMoundCenter(softBody.breastLeft, palmL, palmNrmL, softBody.rigTuning.collisionRadius);
                Vector3 dirL = -palmNrmL;
                BuildSquishFrame(_sqCMats, _sqCData, centerL, dirL); // dirL matches shader's (0, 0, +1)!
                float distToPalmL = Vector3.Dot(palmL - centerL, dirL);
                float stopPlaneL = Mathf.Clamp(distToPalmL - palmSquishPressMeters * w, stopMin, rayLen);
                squishDistL = Mathf.Clamp01(stopPlaneL / rayLen);

                // Right breast mound center -> shader's Ray B uses dirL=(0, 0, -1), so frame Z = +palmNrmR -> -Z = -palmNrmR!
                Vector3 centerR = EstimateBreastMoundCenter(softBody.breastRight, palmR, palmNrmR, softBody.rigTuning.collisionRadius);
                Vector3 dirR = -palmNrmR;
                BuildSquishFrame(_sqHMats, _sqHData, centerR, -dirR); // -Z == dirR!
                float distToPalmR = Vector3.Dot(palmR - centerR, dirR);
                float stopPlaneR = Mathf.Clamp(distToPalmR - palmSquishPressMeters * w, stopMin, rayLen);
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

            // 4. Push everything cleanly via MaterialPropertyBlock (never mutates shared .mat assets!)
            bodySkinnedMesh.GetPropertyBlock(_mpb);
            _mpb.SetFloat(IdAvatarScale, 1.0f);
            _mpb.SetFloat(IdBaseScale, 1.0f);
            _mpb.SetFloat(IdSizeScale, 1.0f);

            _mpb.SetMatrixArray(IdTouchSelfMat, _touchSelfMats);
            _mpb.SetVectorArray(IdTouchSelfDat, _touchSelfData);
            _mpb.SetMatrixArray(IdTouchOtherMat, _touchOtherMats);
            _mpb.SetVectorArray(IdTouchOtherDat, _touchOtherData);

            bool anyTouch = enableTouchDent && (selfCount > 0 || otherCount > 0);
            _mpb.SetFloat(IdTouchEnable, anyTouch ? 1.0f : 0.0f);
            _mpb.SetFloat(IdTouchDepth, touchDepthMeters * Mathf.Max(w, otherCount > 0 ? 1.0f : 0.0f));
            _mpb.SetFloat(IdTouchRadius, touchRadiusMeters * sizeScale);
            _mpb.SetFloat(IdTouchNormalEps, touchNormalEpsMeters);
            _mpb.SetFloat(IdTouchRange, touchRangeMeters);

            _mpb.SetMatrixArray(IdSqCMat, _sqCMats);
            _mpb.SetVectorArray(IdSqCDat, _sqCData);
            _mpb.SetMatrixArray(IdSqHMat, _sqHMats);
            _mpb.SetVectorArray(IdSqHDat, _sqHData);

            bool squishOn = enablePalmSquishBulge && w > 0.02f;
            _mpb.SetFloat(IdSquishEnable, squishOn ? 1.0f : 0.0f);
            _mpb.SetFloat(IdSquishUnit, 1.0f);
            _mpb.SetFloat(IdSquishMode, 0.0f); // 0 = all (runs Left Ray A + Right Ray B simultaneously!)
            _mpb.SetFloat(IdSquishStrength, squishStrength * w);
            _mpb.SetFloat(IdSquishMax, squishMaxMeters * sizeScale);
            _mpb.SetFloat(IdSquishFalloff, squishFalloffMeters * sizeScale);
            _mpb.SetFloat(IdSquishSpread, squishSpreadBulge);
            _mpb.SetFloat(IdSquishBias, 0.0f);
            _mpb.SetFloat(IdSquishLayer, 0.0f);
            _mpb.SetFloat(IdSquishShade, squishShadeDepthMeters);
            _mpb.SetColor(IdSquishShadeColor, squishShadeColor);

            _mpb.SetFloat(IdSquishDist, squishDistL);
            _mpb.SetFloat(IdSquishDistB, squishDistR);
            _mpb.SetFloat(IdSquishDistD, 1.0f); // Unused sit ray = no hit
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
            // Place squish origin ~collisionRadius inward along palmInnerNormal from the palm contact point
            // so the ray from mound center toward the palm is strictly centered on the palm cup!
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
            // GPZ custom_insert.hlsl reads: asint(_VRChatContact_Data_GPZ_TouchSelf[8].y)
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
            // GPZ_SquishFrameOf checks: if (asint(data.y) > 0 && m._m33 > 0.5)
            data[8] = new Vector4(0f, IntBitsToFloat(1), 0f, 0f);
        }

        private static float IntBitsToFloat(int value)
        {
            return BitConverter.ToSingle(BitConverter.GetBytes(value), 0);
        }
    }
}
