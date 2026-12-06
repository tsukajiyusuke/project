using System;
using UnityEngine;
using VRM;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Reusable soft-body breast controller built on top of UniVRM 0.x VRMSpringBone.
    /// Executes deterministically right after Animator and VRMSpringBone (DefaultExecutionOrder 12000)
    /// to provide:
    ///   - Posture-aware gravity sag/spread (required)
    ///   - Shared body/arm/leg/floor anti-clipping and strict cone angle clamp (required)
    ///   - 2nd-stage inertia + parallel translation + volume-preserving squish (tayuntayun_soft feel)
    ///   - VR hand interaction: Grab ON/OFF toggle and Contact Full/Subtle mode switch
    ///   - Non-penetrating kinematic surface colliders so PhysicsHandFollower is pushed back by motions
    /// </summary>
    [DefaultExecutionOrder(12000)]
    public class SoftBodyBreastController : MonoBehaviour
    {
        [Header("Configuration")]
        public SoftBodyBreastPreset preset;
        public MilltinaNoBraBodyShape bodyShape = MilltinaNoBraBodyShape.NoBra_Big100_Cow100;
        public BodyShapeRigTuning rigTuning = BodyShapeRigTuning.CreateDefault(MilltinaNoBraBodyShape.NoBra_Big100_Cow100);
        public bool deactivateBraMeshForNoBra = true;

        [Header("VR Interaction Controls")]
        [Tooltip("Subtle: gentle motion-friendly response. Full: expressive marshmallow_PB style response.")]
        public ContactInteractionMode contactMode = ContactInteractionMode.Subtle;
        [Tooltip("Toggle VR grab/pull interaction ON/OFF so motions are never disturbed unless desired.")]
        public bool enableGrab = false;

        [Header("Bone & SpringBone References")]
        public Transform characterRoot;
        public Transform chestBone;
        public Transform breastLeft;
        public Transform breastRight;
        public Transform springProxyLeft;
        public Transform springProxyRight;
        public VRMSpringBone breastSpringBone;

        [Header("Kinematic Surface Colliders (Push Back VR Physics Hands)")]
        public SphereCollider surfaceColliderLeft;
        public SphereCollider surfaceColliderRight;

        private struct BreastRuntimeState
        {
            public bool initialized;
            public Vector3 restLocalPos;
            public Quaternion restLocalRot;
            public Vector3 restLocalScale;
            public Quaternion restProxyLocalRot;
            public Vector3 localForwardAxis; // direction from breast root toward tip in breast local space
            public Vector3 inertiaOffset;
            public Vector3 inertiaVelocity;
            public Vector3 grabOffsetLocal;
            public float currentSquish;
            public SoftBodyContactSource activeGrabber;
        }

        private BreastRuntimeState _stateL;
        private BreastRuntimeState _stateR;
        private Vector3 _prevRootPos;
        private bool _hasPrevRootPos;

        public float LastLeftSquish => _stateL.currentSquish;
        public float LastRightSquish => _stateR.currentSquish;
        public bool IsAnyBreastGrabbed => _stateL.activeGrabber != null || _stateR.activeGrabber != null;

        private void Awake()
        {
            if (characterRoot == null) characterRoot = transform;
            EnsurePreset();
            InitializeState();
            ApplyBodyShape();
        }

        private void OnEnable()
        {
            if (characterRoot == null) characterRoot = transform;
            _prevRootPos = characterRoot.position;
            _hasPrevRootPos = true;
            SyncSpringBoneFromPreset();
        }

        public void EnsurePreset()
        {
            if (preset == null)
            {
                preset = ScriptableObject.CreateInstance<SoftBodyBreastPreset>();
                preset.ResetToTayunTayunSoftDefaults();
            }
        }

        public void SetBodyShape(MilltinaNoBraBodyShape newShape, bool reinitializeRest = false)
        {
            bodyShape = newShape;
            rigTuning = BodyShapeRigTuning.CreateDefault(newShape);
            ApplyBodyShape();
            SyncSpringBoneFromPreset();
            SyncSurfaceColliders();
            if (reinitializeRest && Application.isPlaying)
            {
                ResetSimulationState();
            }
        }

        public void ApplyBodyShape()
        {
            var renderers = GetComponentsInChildren<SkinnedMeshRenderer>(true);
            foreach (var smr in renderers)
            {
                if (smr == null || smr.sharedMesh == null) continue;

                if (deactivateBraMeshForNoBra &&
                    smr.gameObject.name.IndexOf("cloth_bra", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    smr.gameObject.SetActive(false);
                }

                Mesh mesh = smr.sharedMesh;
                int count = mesh.blendShapeCount;
                for (int i = 0; i < count; i++)
                {
                    string bsName = mesh.GetBlendShapeName(i);
                    // Option Y: Drive (Wear bra)Breasts_Big & (Wear bra)Breasts_Cow for 3 distinct sizes on bare body
                    // (16.06cm / 14.58cm / 15.42cm), while hiding bra mesh and running No_bra physics.
                    if (string.Equals(bsName, "(Wear bra)Breasts_Big", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(bsName, "Breasts_Big", StringComparison.OrdinalIgnoreCase))
                    {
                        smr.SetBlendShapeWeight(i, rigTuning.breastsBigWeight);
                    }
                    else if (string.Equals(bsName, "(Wear bra)Breasts_Cow", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bsName, "Breasts_Cow", StringComparison.OrdinalIgnoreCase))
                    {
                        smr.SetBlendShapeWeight(i, rigTuning.breastsCowWeight);
                    }
                    else if (string.Equals(bsName, "(Wear bra)Breasts_Normal", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bsName, "(No bra)Breasts_Cow", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bsName, "(No bra)Breasts_Small", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bsName, "Breasts_Small", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bsName, "Breasts_Flat", StringComparison.OrdinalIgnoreCase))
                    {
                        smr.SetBlendShapeWeight(i, 0f);
                    }
                }
            }

            SyncSurfaceColliders();
        }

        public void SyncSpringBoneFromPreset()
        {
            if (breastSpringBone == null || preset == null) return;
            breastSpringBone.m_stiffnessForce = preset.springStiffness;
            breastSpringBone.m_dragForce = preset.springDrag;
            breastSpringBone.m_gravityPower = preset.springGravityPower;
            breastSpringBone.m_hitRadius = Mathf.Max(0.02f, rigTuning.collisionRadius * 0.85f);
        }

        public void SyncSurfaceColliders()
        {
            float r = Mathf.Max(0.03f, rigTuning.collisionRadius * rigTuning.colliderScale);
            if (surfaceColliderLeft != null)
            {
                surfaceColliderLeft.radius = r;
            }
            if (surfaceColliderRight != null)
            {
                surfaceColliderRight.radius = r;
            }
        }

        public void ResetSimulationState()
        {
            _stateL.inertiaOffset = Vector3.zero;
            _stateL.inertiaVelocity = Vector3.zero;
            _stateL.grabOffsetLocal = Vector3.zero;
            _stateL.currentSquish = 0f;
            _stateL.activeGrabber = null;

            _stateR.inertiaOffset = Vector3.zero;
            _stateR.inertiaVelocity = Vector3.zero;
            _stateR.grabOffsetLocal = Vector3.zero;
            _stateR.currentSquish = 0f;
            _stateR.activeGrabber = null;

            if (breastSpringBone != null)
            {
                breastSpringBone.Setup(force: false);
                breastSpringBone.ExternalForce = Vector3.zero;
                breastSpringBone.ReinitializeRotation();
            }
            if (characterRoot != null)
            {
                _prevRootPos = characterRoot.position;
                _hasPrevRootPos = true;
            }
        }

        private void InitializeState()
        {
            InitSide(breastLeft, springProxyLeft, true, ref _stateL);
            InitSide(breastRight, springProxyRight, false, ref _stateR);
        }

        private void InitSide(Transform breast, Transform proxy, bool isLeft, ref BreastRuntimeState st)
        {
            if (breast == null) return;
            st.restLocalPos = breast.localPosition;
            st.restLocalRot = breast.localRotation;
            st.restLocalScale = breast.localScale;
            st.restProxyLocalRot = proxy != null ? proxy.localRotation : Quaternion.identity;

            // Compute breast forward direction in breast-local space using child bone or chest forward fallback
            if (breast.childCount > 0 && breast.GetChild(0).localPosition.sqrMagnitude > 1e-6f)
            {
                st.localForwardAxis = breast.GetChild(0).localPosition.normalized;
            }
            else if (chestBone != null)
            {
                st.localForwardAxis = breast.InverseTransformDirection(chestBone.forward).normalized;
            }
            else
            {
                st.localForwardAxis = Vector3.forward;
            }

            st.initialized = true;
        }

        private void LateUpdate()
        {
            StepSoftBody(Time.deltaTime);
        }

        /// <summary>
        /// Deterministic simulation step usable by both LateUpdate and batch preview recording.
        /// </summary>
        public void StepSoftBody(float rawDeltaTime)
        {
            if (chestBone == null || breastLeft == null || breastRight == null) return;
            if (characterRoot == null) characterRoot = transform;
            EnsurePreset();

            if (!_stateL.initialized || !_stateR.initialized)
            {
                InitializeState();
            }

            // Detect teleport or sudden root jump -> reset velocity cleanly to prevent explosions
            if (characterRoot != null)
            {
                if (_hasPrevRootPos &&
                    Vector3.Distance(characterRoot.position, _prevRootPos) > preset.teleportResetDistance)
                {
                    ResetSimulationState();
                }
                _prevRootPos = characterRoot.position;
                _hasPrevRootPos = true;
            }

            float dt = Mathf.Clamp(rawDeltaTime, 1e-4f, preset.maxDeltaTime);

            // Compute posture-relative gravity vector in Chest local space
            Vector3 worldGravDir = Physics.gravity.sqrMagnitude > 1e-4f
                ? Physics.gravity.normalized
                : Vector3.down;
            Vector3 chestLocalGrav = chestBone.InverseTransformDirection(worldGravDir);

            // Evaluate Left and Right independently
            EvaluateBreastSide(breastLeft, springProxyLeft, true, chestLocalGrav, dt,
                ref _stateL, out Vector3 posOffsetL, out Quaternion rotDeltaL, out Vector3 scaleL, out Vector3 tipWorldL);
            EvaluateBreastSide(breastRight, springProxyRight, false, chestLocalGrav, dt,
                ref _stateR, out Vector3 posOffsetR, out Quaternion rotDeltaR, out Vector3 scaleR, out Vector3 tipWorldR);

            // Mutual inter-breast anti-clipping & gentle press squish
            float minSeparation = Mathf.Max(0.04f, rigTuning.interBreastRadius * 2f);
            Vector3 between = tipWorldL - tipWorldR;
            float sep = between.magnitude;
            if (sep < minSeparation && sep > 1e-5f)
            {
                float overlap = (minSeparation - sep) * 0.5f * preset.interBreastPushStrength;
                Vector3 pushDirChest = chestBone.InverseTransformDirection(between / sep);
                posOffsetL += pushDirChest * overlap;
                posOffsetR -= pushDirChest * overlap;

                float interSquish = Mathf.Clamp01((minSeparation - sep) / minSeparation) * 0.25f;
                scaleL = ApplyVolumeSquish(scaleL, interSquish);
                scaleR = ApplyVolumeSquish(scaleR, interSquish);
            }

            // Apply final clamped transforms onto real Breast_L / Breast_R
            ApplyFinalTransform(breastLeft, ref _stateL, true, posOffsetL, rotDeltaL, scaleL);
            ApplyFinalTransform(breastRight, ref _stateR, false, posOffsetR, rotDeltaR, scaleR);

            // Enforce floor plane anti-clipping in world space (required for crawling/lying poses)
            if (preset.enableFloorCollision)
            {
                EnforceFloorPlane(breastLeft, rigTuning.collisionRadius);
                EnforceFloorPlane(breastRight, rigTuning.collisionRadius);
            }
        }

        private void EvaluateBreastSide(
            Transform breast,
            Transform proxy,
            bool isLeft,
            Vector3 chestLocalGrav,
            float dt,
            ref BreastRuntimeState st,
            out Vector3 totalPosOffsetChest,
            out Quaternion totalRotDeltaLocal,
            out Vector3 finalScale,
            out Vector3 predictedTipWorld)
        {
            float sign = isLeft ? 1f : -1f;
            float len = Mathf.Max(0.05f, rigTuning.springLength);

            // 1. Primary spring deflection from UniVRM VRMSpringBone proxy in CHEST local space
            //    (Left-multiplication delta: maps proxy rest orientation -> proxy current orientation in Chest space)
            Quaternion springDeltaChest = Quaternion.identity;
            Vector3 primaryTipDeltaChest = Vector3.zero;
            if (proxy != null)
            {
                springDeltaChest = proxy.localRotation * Quaternion.Inverse(st.restProxyLocalRot);
                Vector3 restDir = st.restProxyLocalRot * Vector3.forward;
                Vector3 curDir = proxy.localRotation * Vector3.forward;
                primaryTipDeltaChest = (curDir - restDir) * len;
            }

            // 2. 2nd-stage inertia layer (tayuntayun_soft double-spring overshoot in Chest space)
            Vector3 blendedTipDelta = primaryTipDeltaChest;
            Quaternion primaryPlusInertiaChest = springDeltaChest;
            if (preset.enableInertiaLayer)
            {
                float omega = preset.inertiaFrequency;
                float zeta = preset.inertiaDamping;
                Vector3 force = (primaryTipDeltaChest - st.inertiaOffset) * (omega * omega)
                                - st.inertiaVelocity * (2f * zeta * omega);
                st.inertiaVelocity += force * dt;
                st.inertiaOffset += st.inertiaVelocity * dt;
                st.inertiaOffset = Vector3.ClampMagnitude(st.inertiaOffset, preset.maxTranslationMeters * 3.0f);
                blendedTipDelta = Vector3.Lerp(primaryTipDeltaChest, st.inertiaOffset, preset.inertiaBlend);

                Vector3 restDir = st.restProxyLocalRot * Vector3.forward;
                Vector3 inertiaDir = (restDir * len + st.inertiaOffset).normalized;
                Quaternion inertiaRotChest = Quaternion.FromToRotation(restDir, inertiaDir);
                primaryPlusInertiaChest = Quaternion.Slerp(springDeltaChest, inertiaRotChest, preset.inertiaBlend);
            }

            // 3. Posture-aware gravity in CHEST space (deviation from upright rest pose so upright = 0 extra sag,
            //    while forward lean, supine, and side-lying smoothly shift/sag/spread without saturating the 35 deg clamp!)
            Vector3 uprightGravChest = new Vector3(0f, -1f, 0f);
            Vector3 gravDeviation = chestLocalGrav - uprightGravChest; // ~0 when upright!
            float supineFactor = Mathf.Clamp01(-chestLocalGrav.z);
            Vector3 restDirChest = new Vector3(sign * 0.14f, 0f, 0.99f).normalized;
            Vector3 gravPull = restDirChest + gravDeviation * (0.42f * preset.gravityFalloff);
            gravPull.x += sign * supineFactor * 0.28f * preset.gravityFalloff; // natural lateral spread when supine
            Quaternion gravityRotChest = gravPull.sqrMagnitude > 1e-5f
                ? Quaternion.FromToRotation(restDirChest, gravPull.normalized)
                : Quaternion.identity;
            float gravAngle = Quaternion.Angle(Quaternion.identity, gravityRotChest);
            float maxGravAngle = Mathf.Max(preset.gravityMaxPitchDeg, preset.gravityMaxYawDeg);
            if (gravAngle > maxGravAngle)
            {
                gravityRotChest = Quaternion.RotateTowards(Quaternion.identity, gravityRotChest, maxGravAngle);
            }

            Vector3 gravityDeltaChest = new Vector3(
                (gravDeviation.x + sign * supineFactor * 0.45f) * preset.gravityMaxTranslationMeters * preset.gravityFalloff,
                gravDeviation.y * 0.5f * preset.gravityMaxTranslationMeters * preset.gravityFalloff,
                gravDeviation.z * preset.gravityMaxTranslationMeters * preset.gravityFalloff
            );

            // 4. Parallel bone translation (X/Y slide from spring momentum)
            Vector3 parallelOffsetChest = Vector3.zero;
            if (preset.enableParallelTranslation)
            {
                parallelOffsetChest = new Vector3(
                    blendedTipDelta.x * preset.parallelStrengthX,
                    blendedTipDelta.y * preset.parallelStrengthY,
                    blendedTipDelta.z * 0.35f
                );
                parallelOffsetChest = Vector3.ClampMagnitude(parallelOffsetChest, preset.maxTranslationMeters);
            }

            // 5. VR Contact & Grab interaction (Full vs Subtle, Grab ON/OFF)
            Vector3 breastCenterWorld = breast.parent.TransformPoint(st.restLocalPos) +
                                        breast.parent.TransformDirection(st.restLocalRot * st.localForwardAxis) * (len * 0.5f);
            float contactDispGain = contactMode == ContactInteractionMode.Full
                ? preset.fullContactDisplacementGain
                : preset.subtleContactDisplacementGain;
            float contactSquishGain = contactMode == ContactInteractionMode.Full
                ? preset.fullContactSquishGain
                : preset.subtleContactSquishGain;

            Vector3 contactPushChest = Vector3.zero;
            float contactSquish = 0f;
            Vector3 targetGrabChest = Vector3.zero;
            bool grabActiveThisFrame = false;

            if (!enableGrab)
            {
                st.activeGrabber = null;
            }

            foreach (var src in SoftBodyContactSource.ActiveSources)
            {
                if (src == null || !src.isActiveAndEnabled) continue;

                Vector3 srcPos = src.ContactWorldPosition;
                Vector3 toBreast = breastCenterWorld - srcPos;
                float dist = toBreast.magnitude;
                float combinedRadius = rigTuning.collisionRadius + src.radius;

                // Grab handling (only when enableGrab == true)
                if (enableGrab && src.isGrabbing)
                {
                    if (st.activeGrabber == null && dist <= preset.grabReachMeters)
                    {
                        st.activeGrabber = src;
                    }
                    if (st.activeGrabber == src)
                    {
                        grabActiveThisFrame = true;
                        Vector3 pullWorld = src.TargetWorldPosition - breastCenterWorld;
                        Vector3 pullChest = chestBone.InverseTransformDirection(pullWorld);
                        targetGrabChest = Vector3.ClampMagnitude(pullChest, preset.maxGrabPullMeters);
                        continue;
                    }
                }
                else if (st.activeGrabber == src)
                {
                    st.activeGrabber = null;
                }

                // Non-penetrating push pressure from PhysicsHandFollower (Target - SurfaceHand)
                Vector3 pressureWorld = src.PushPressureVector;
                float pressureMag = pressureWorld.magnitude;
                bool withinContactRange = dist < (combinedRadius + 0.03f);

                if (withinContactRange)
                {
                    float overlap = Mathf.Max(0f, combinedRadius - dist);
                    Vector3 pushDirWorld = dist > 1e-5f ? (toBreast / dist) : -chestBone.forward;

                    // Combine direct overlap with Target-Follower pressure projected toward breast
                    float projectedPressure = Mathf.Max(0f, Vector3.Dot(pressureWorld, pushDirWorld));
                    float totalPushMeters = (overlap + projectedPressure * 0.75f) * src.pressureMultiplier;

                    if (totalPushMeters > 1e-4f)
                    {
                        Vector3 pushChest = chestBone.InverseTransformDirection(pushDirWorld * totalPushMeters);
                        contactPushChest += pushChest * contactDispGain;
                        float normalizedSquish = Mathf.Clamp01(totalPushMeters / Mathf.Max(0.02f, rigTuning.collisionRadius));
                        contactSquish = Mathf.Max(contactSquish, normalizedSquish * contactSquishGain);
                    }
                }
            }

            if (!grabActiveThisFrame)
            {
                st.activeGrabber = null;
                targetGrabChest = Vector3.zero;
            }

            st.grabOffsetLocal = Vector3.Lerp(st.grabOffsetLocal, targetGrabChest, 1f - Mathf.Exp(-preset.grabFollowSpeed * dt));

            // Feed gentle impulse back into inertia velocity when pushed/grabbed for natural rebound
            if (contactPushChest.sqrMagnitude > 1e-7f)
            {
                st.inertiaVelocity += contactPushChest * 2.5f;
            }

            // Build grab rotation delta (clamped safely)
            Quaternion grabRotLocal = Quaternion.identity;
            if (st.grabOffsetLocal.sqrMagnitude > 1e-7f)
            {
                float yaw = Mathf.Clamp((st.grabOffsetLocal.x / Mathf.Max(0.01f, preset.maxGrabPullMeters)) * preset.maxGrabPullAngleDeg,
                    -preset.maxGrabPullAngleDeg, preset.maxGrabPullAngleDeg);
                float pitch = Mathf.Clamp((-st.grabOffsetLocal.y / Mathf.Max(0.01f, preset.maxGrabPullMeters)) * preset.maxGrabPullAngleDeg,
                    -preset.maxGrabPullAngleDeg, preset.maxGrabPullAngleDeg);
                grabRotLocal = Quaternion.Euler(pitch, yaw, 0f);
            }

            // Combine rotations and translations
            Vector3 restPosOffset = rigTuning.restLocalPositionOffsetL;
            if (!isLeft) restPosOffset.x = -restPosOffset.x;

            totalPosOffsetChest = restPosOffset + parallelOffsetChest + gravityDeltaChest + contactPushChest + st.grabOffsetLocal;
            totalPosOffsetChest = Vector3.ClampMagnitude(totalPosOffsetChest, preset.maxTranslationMeters + preset.maxGrabPullMeters);

            // Convert contact push into gentle rotation tilt in Chest space
            Quaternion contactRotChest = Quaternion.Euler(
                Mathf.Clamp(-contactPushChest.y * 320f, -15f, 15f),
                Mathf.Clamp(contactPushChest.x * 320f, -15f, 15f),
                0f
            );

            // All delta rotations are consistently expressed in CHEST local space!
            totalRotDeltaLocal = primaryPlusInertiaChest * gravityRotChest * contactRotChest * grabRotLocal;

            // Volume-preserving squish & stretch scale along the breast bone's ACTUAL forward local axis
            // (e.g., local +Y on Milltina's Blender-exported FBX bones!)
            float motionStretch = Mathf.Clamp01(blendedTipDelta.magnitude / Mathf.Max(0.02f, preset.maxTranslationMeters)) * 0.35f;
            float grabStretch = Mathf.Clamp01(st.grabOffsetLocal.magnitude / Mathf.Max(0.01f, preset.maxGrabPullMeters)) * 0.6f;
            float targetSquish = Mathf.Clamp01(contactSquish);
            st.currentSquish = Mathf.Lerp(st.currentSquish, targetSquish, 1f - Mathf.Exp(-18f * dt));

            finalScale = st.restLocalScale;
            if (preset.enableVolumeSquish)
            {
                finalScale = ApplyVolumeSquish(finalScale, st.currentSquish, st.localForwardAxis);
                float stretch = Mathf.Clamp((motionStretch + grabStretch) * preset.maxStretchScale, 0f, preset.maxStretchScale);
                if (stretch > 1e-4f)
                {
                    float radialShrink = 1f / Mathf.Sqrt(1f + stretch * preset.volumePreserveRatio);
                    finalScale = ApplyAxisScale(finalScale, st.localForwardAxis, 1f + stretch, radialShrink);
                }
            }

            predictedTipWorld = breastCenterWorld + chestBone.TransformDirection(totalPosOffsetChest);
        }

        private Vector3 ApplyVolumeSquish(Vector3 baseScale, float squish01, Vector3 forwardAxisLocal)
        {
            float s = Mathf.Clamp(squish01 * preset.maxSquishScale, 0f, preset.maxSquishScale);
            if (s <= 1e-4f) return baseScale;
            float compress = Mathf.Max(0.6f, 1f - s);
            float expand = 1f + s * preset.volumePreserveRatio;
            return ApplyAxisScale(baseScale, forwardAxisLocal, compress, expand);
        }

        private Vector3 ApplyVolumeSquish(Vector3 baseScale, float squish01)
        {
            return ApplyVolumeSquish(baseScale, squish01, _stateL.initialized ? _stateL.localForwardAxis : Vector3.up);
        }

        private static Vector3 ApplyAxisScale(Vector3 baseScale, Vector3 forwardAxisLocal, float axialScale, float radialScale)
        {
            float ax = Mathf.Abs(forwardAxisLocal.x);
            float ay = Mathf.Abs(forwardAxisLocal.y);
            float az = Mathf.Abs(forwardAxisLocal.z);
            if (ax >= ay && ax >= az)
            {
                return new Vector3(baseScale.x * axialScale, baseScale.y * radialScale, baseScale.z * radialScale);
            }
            if (ay >= ax && ay >= az)
            {
                return new Vector3(baseScale.x * radialScale, baseScale.y * axialScale, baseScale.z * radialScale);
            }
            return new Vector3(baseScale.x * radialScale, baseScale.y * radialScale, baseScale.z * axialScale);
        }

        private void ApplyFinalTransform(
            Transform breast,
            ref BreastRuntimeState st,
            bool isLeft,
            Vector3 posOffsetChest,
            Quaternion rotDeltaChest,
            Vector3 scale)
        {
            // Apply strict cone angle clamp (default 35 deg) in Chest space so bone can NEVER invert or clip ribcage
            float maxAngle = Mathf.Clamp(rigTuning.limitAngle > 0f ? rigTuning.limitAngle : preset.defaultLimitAngleDeg, 5f, 60f);
            float angle = Quaternion.Angle(Quaternion.identity, rotDeltaChest);
            if (angle > maxAngle)
            {
                rotDeltaChest = Quaternion.RotateTowards(Quaternion.identity, rotDeltaChest, maxAngle);
            }

            // Convert Chest-space offset into breast parent space
            Vector3 offsetInParent = breast.parent == chestBone
                ? posOffsetChest
                : breast.parent.InverseTransformDirection(chestBone.TransformDirection(posOffsetChest));

            breast.localPosition = st.restLocalPos + offsetInParent;

            // Left-multiply Chest-space delta rotation onto st.restLocalRot so rotation occurs cleanly
            // around Chest's axes regardless of Blender/Maya bone roll orientation!
            if (breast.parent == chestBone)
            {
                breast.localRotation = rotDeltaChest * st.restLocalRot;
            }
            else
            {
                Quaternion parentToChest = Quaternion.Inverse(chestBone.rotation) * breast.parent.rotation;
                Quaternion rotDeltaParent = Quaternion.Inverse(parentToChest) * rotDeltaChest * parentToChest;
                breast.localRotation = rotDeltaParent * st.restLocalRot;
            }

            breast.localScale = new Vector3(
                Mathf.Clamp(scale.x, 0.65f, 1.35f),
                Mathf.Clamp(scale.y, 0.65f, 1.35f),
                Mathf.Clamp(scale.z, 0.65f, 1.35f)
            );
        }

        private void EnforceFloorPlane(Transform breast, float radius)
        {
            float minWorldY = preset.floorY + preset.floorMargin + radius * 0.5f;
            Vector3 worldPos = breast.position;
            if (worldPos.y < minWorldY)
            {
                worldPos.y = minWorldY;
                breast.position = worldPos;
            }
        }
    }
}
