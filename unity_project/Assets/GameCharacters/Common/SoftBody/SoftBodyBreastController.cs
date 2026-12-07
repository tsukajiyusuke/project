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
        public Transform breastTipLeft;
        public Transform breastTipRight;
        public Transform springProxyLeft;
        public Transform springProxyRight;
        public VRMSpringBone breastSpringBone;
        public VRMSpringBone[] additionalSpringBones;

        [Header("Kinematic Surface Colliders (Push Back VR Physics Hands)")]
        public SphereCollider surfaceColliderLeft;
        public SphereCollider surfaceColliderRight;

        [Header("Self-Limb Colliders (Model's Own Arms, Forearms, Hands & Thighs)")]
        public SelfLimbCollider[] selfLimbColliders;

        private struct BreastRuntimeState
        {
            public bool initialized;
            public Vector3 restLocalPos;
            public Quaternion restLocalRot;
            public Vector3 restLocalScale;
            public Quaternion restTipLocalRot;
            public Quaternion restProxyLocalRot;
            public Vector3 localForwardAxis; // direction from breast root toward tip in breast local space
            public Vector3 restForwardChest; // breast forward direction in Chest local space at rest
            public Vector3 restChestLocalGrav; // world-down in Chest local space at upright rest
            public float outwardSignX; // -1 for Left (-X in Unity), +1 for Right (+X in Unity)
            public Vector3 stage1Offset; // Stage 1 PhysBone displacement in Chest space
            public Vector3 stage1Velocity;
            public Vector3 inertiaOffset; // Stage 2 Inertia displacement in Chest space
            public Vector3 inertiaVelocity;
            public Vector3 smoothedGravTarget; // Smoothed posture gravity target to prevent parallel-translation spikes on rapid flips
            public Vector3 tipLagOffset;
            public Vector3 tipLagVelocity;
            public Vector3 grabOffsetLocal;
            public Vector3 prevGrabOffsetLocal;
            public Vector3 smoothedSelfLimbPush;
            public Vector3 prevSelfLimbPush;
            public float currentSelfLimbSquish;
            public float currentSquish;
            public SoftBodyContactSource activeGrabber;
        }

        private BreastRuntimeState _stateL;
        private BreastRuntimeState _stateR;
        private Vector3 _prevRootPos;
        private bool _hasPrevRootPos;
        private Vector3 _prevChestPos;
        private Vector3 _prevChestVel;
        private Quaternion _prevChestRot;
        private Vector3 _prevChestAngVel;
        private bool _hasPrevChestKinematics;
        private float _restTipSeparation = 0.118f;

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
                    else if (string.Equals(bsName, "(Wear bra)Nipple_ON", StringComparison.OrdinalIgnoreCase))
                    {
                        smr.SetBlendShapeWeight(i, rigTuning.nippleOnWeight);
                    }
                    else if (string.Equals(bsName, "(Wear bra)Breasts_Normal", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bsName, "(No bra)Breasts_Cow", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bsName, "(No bra)Breasts_Small", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(bsName, "(No bra)Nipple_ON", StringComparison.OrdinalIgnoreCase) ||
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
            // Match marshmallow_PB PhysBone_L/R radius = 0.03m so limb collisions work without scraping ribcage at rest
            breastSpringBone.m_hitRadius = 0.030f;
        }

        public void SyncSurfaceColliders()
        {
            float targetWorldR = Mathf.Max(0.03f, rigTuning.collisionRadius * rigTuning.colliderScale);
            if (surfaceColliderLeft != null)
            {
                Vector3 ls = surfaceColliderLeft.transform.lossyScale;
                float maxScale = Mathf.Max(0.01f, Mathf.Max(Mathf.Abs(ls.x), Mathf.Max(Mathf.Abs(ls.y), Mathf.Abs(ls.z))));
                surfaceColliderLeft.radius = targetWorldR / maxScale;
            }
            if (surfaceColliderRight != null)
            {
                Vector3 ls = surfaceColliderRight.transform.lossyScale;
                float maxScale = Mathf.Max(0.01f, Mathf.Max(Mathf.Abs(ls.x), Mathf.Max(Mathf.Abs(ls.y), Mathf.Abs(ls.z))));
                surfaceColliderRight.radius = targetWorldR / maxScale;
            }
        }

        public void ResetSimulationState()
        {
            _stateL.stage1Offset = Vector3.zero;
            _stateL.stage1Velocity = Vector3.zero;
            _stateL.inertiaOffset = Vector3.zero;
            _stateL.inertiaVelocity = Vector3.zero;
            _stateL.smoothedGravTarget = Vector3.zero;
            _stateL.tipLagOffset = Vector3.zero;
            _stateL.tipLagVelocity = Vector3.zero;
            _stateL.grabOffsetLocal = Vector3.zero;
            _stateL.prevGrabOffsetLocal = Vector3.zero;
            _stateL.smoothedSelfLimbPush = Vector3.zero;
            _stateL.prevSelfLimbPush = Vector3.zero;
            _stateL.currentSelfLimbSquish = 0f;
            _stateL.currentSquish = 0f;
            _stateL.activeGrabber = null;

            _stateR.stage1Offset = Vector3.zero;
            _stateR.stage1Velocity = Vector3.zero;
            _stateR.inertiaOffset = Vector3.zero;
            _stateR.inertiaVelocity = Vector3.zero;
            _stateR.smoothedGravTarget = Vector3.zero;
            _stateR.tipLagOffset = Vector3.zero;
            _stateR.tipLagVelocity = Vector3.zero;
            _stateR.grabOffsetLocal = Vector3.zero;
            _stateR.prevGrabOffsetLocal = Vector3.zero;
            _stateR.smoothedSelfLimbPush = Vector3.zero;
            _stateR.prevSelfLimbPush = Vector3.zero;
            _stateR.currentSelfLimbSquish = 0f;
            _stateR.currentSquish = 0f;
            _stateR.activeGrabber = null;

            if (breastSpringBone != null)
            {
                breastSpringBone.Setup(force: false);
                breastSpringBone.ExternalForce = Vector3.zero;
                breastSpringBone.ReinitializeRotation();
            }
            if (additionalSpringBones != null)
            {
                foreach (var sb in additionalSpringBones)
                {
                    if (sb == null) continue;
                    sb.Setup(force: false);
                    sb.ExternalForce = Vector3.zero;
                    sb.ReinitializeRotation();
                }
            }
            if (characterRoot != null)
            {
                _prevRootPos = characterRoot.position;
                _hasPrevRootPos = true;
            }
            if (chestBone != null)
            {
                _prevChestPos = chestBone.position;
                _prevChestVel = Vector3.zero;
                _prevChestRot = chestBone.rotation;
                _prevChestAngVel = Vector3.zero;
                _hasPrevChestKinematics = true;
            }
        }

        private void InitializeState()
        {
            if (breastTipLeft == null && breastLeft != null && breastLeft.childCount > 0)
            {
                breastTipLeft = breastLeft.Find("Breast_L.001") ?? breastLeft.GetChild(0);
            }
            if (breastTipRight == null && breastRight != null && breastRight.childCount > 0)
            {
                breastTipRight = breastRight.Find("Breast_R.001") ?? breastRight.GetChild(0);
            }
            InitSide(breastLeft, breastTipLeft, springProxyLeft, true, ref _stateL);
            InitSide(breastRight, breastTipRight, springProxyRight, false, ref _stateR);

            if (breastLeft != null && breastRight != null && chestBone != null)
            {
                float len = Mathf.Max(0.05f, rigTuning.springLength);
                Vector3 tipL = breastLeft.position + chestBone.TransformDirection(_stateL.restForwardChest) * (len * 0.65f);
                Vector3 tipR = breastRight.position + chestBone.TransformDirection(_stateR.restForwardChest) * (len * 0.65f);
                _restTipSeparation = Mathf.Max(0.06f, Vector3.Distance(tipL, tipR));
            }
        }

        private void InitSide(Transform breast, Transform tip, Transform proxy, bool isLeft, ref BreastRuntimeState st)
        {
            if (breast == null) return;
            st.restLocalPos = breast.localPosition;
            st.restLocalRot = breast.localRotation;
            st.restLocalScale = breast.localScale;
            st.restTipLocalRot = tip != null ? tip.localRotation : Quaternion.identity;
            st.restProxyLocalRot = proxy != null ? proxy.localRotation : Quaternion.identity;

            // Rig-agnostic outward X sign in Chest local space (in Unity, Milltina Left breast is -X, Right is +X!)
            Vector3 breastPosInChest = chestBone != null
                ? chestBone.InverseTransformPoint(breast.position)
                : breast.localPosition;
            st.outwardSignX = Mathf.Abs(breastPosInChest.x) > 1e-4f
                ? Mathf.Sign(breastPosInChest.x)
                : (isLeft ? -1f : 1f);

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

            if (chestBone != null)
            {
                st.restForwardChest = chestBone.InverseTransformDirection(breast.TransformDirection(st.localForwardAxis)).normalized;
                // Record upright world-down in Chest space (handles Milltina's -12.08 deg Chest pitch with 0 rest drift!)
                st.restChestLocalGrav = chestBone.InverseTransformDirection(Vector3.down).normalized;
            }
            else
            {
                st.restForwardChest = Vector3.forward;
                st.restChestLocalGrav = Vector3.down;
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

            // Compute chest linear & angular acceleration in Chest local space (matches PhysBone immobile=0.60 inertia!)
            Vector3 chestLocalAccel = Vector3.zero;
            Vector3 chestLocalAngAccel = Vector3.zero;
            if (_hasPrevChestKinematics)
            {
                Vector3 chestVel = (chestBone.position - _prevChestPos) / dt;
                Vector3 worldAccel = (chestVel - _prevChestVel) / dt;
                worldAccel = Vector3.ClampMagnitude(worldAccel, 24f);
                chestLocalAccel = chestBone.InverseTransformDirection(worldAccel);

                Quaternion dq = chestBone.rotation * Quaternion.Inverse(_prevChestRot);
                dq.ToAngleAxis(out float angDeg, out Vector3 angAxis);
                if (angDeg > 180f) angDeg -= 360f;
                Vector3 chestAngVel = (angAxis.sqrMagnitude > 1e-6f && Mathf.Abs(angDeg) > 1e-3f)
                    ? angAxis.normalized * (angDeg * Mathf.Deg2Rad / dt)
                    : Vector3.zero;
                Vector3 worldAngAccel = Vector3.ClampMagnitude((chestAngVel - _prevChestAngVel) / dt, 40f);
                chestLocalAngAccel = chestBone.InverseTransformDirection(worldAngAccel);

                _prevChestVel = chestVel;
                _prevChestPos = chestBone.position;
                _prevChestAngVel = chestAngVel;
                _prevChestRot = chestBone.rotation;
            }
            else
            {
                _prevChestPos = chestBone.position;
                _prevChestVel = Vector3.zero;
                _prevChestRot = chestBone.rotation;
                _prevChestAngVel = Vector3.zero;
                _hasPrevChestKinematics = true;
            }

            // Compute posture-relative gravity vector in Chest local space
            Vector3 worldGravDir = Physics.gravity.sqrMagnitude > 1e-4f
                ? Physics.gravity.normalized
                : Vector3.down;
            Vector3 chestLocalGrav = chestBone.InverseTransformDirection(worldGravDir);

            // Evaluate Left and Right independently
            EvaluateBreastSide(breastLeft, springProxyLeft, true, chestLocalGrav, chestLocalAccel, chestLocalAngAccel, dt,
                ref _stateL, out Vector3 posOffsetL, out Quaternion rotDeltaL, out Quaternion tipFlexChestL, out Vector3 scaleL, out Vector3 tipWorldL);
            EvaluateBreastSide(breastRight, springProxyRight, false, chestLocalGrav, chestLocalAccel, chestLocalAngAccel, dt,
                ref _stateR, out Vector3 posOffsetR, out Quaternion rotDeltaR, out Quaternion tipFlexChestR, out Vector3 scaleR, out Vector3 tipWorldR);

            // Mutual inter-breast anti-clipping & gentle press squish (never pushes apart at rest!)
            float minSeparation = Mathf.Min(Mathf.Max(0.04f, rigTuning.interBreastRadius * 1.6f), _restTipSeparation * 0.90f);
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
            ApplyFinalTransform(breastLeft, breastTipLeft, ref _stateL, true, posOffsetL, rotDeltaL, tipFlexChestL, scaleL);
            ApplyFinalTransform(breastRight, breastTipRight, ref _stateR, false, posOffsetR, rotDeltaR, tipFlexChestR, scaleR);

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
            Vector3 chestLocalAccel,
            Vector3 chestLocalAngAccel,
            float dt,
            ref BreastRuntimeState st,
            out Vector3 totalPosOffsetChest,
            out Quaternion totalRotDeltaLocal,
            out Quaternion tipFlexDeltaChest,
            out Vector3 finalScale,
            out Vector3 predictedTipWorld)
        {
            float outSign = st.outwardSignX; // -1 for Left (-X), +1 for Right (+X)
            float len = Mathf.Max(0.05f, rigTuning.springLength);
            Vector3 restFwd = st.restForwardChest;

            // 1. Posture-aware gravity target in Chest space (faithful to marshmallow_PB gravity=0.25, gravityFalloff=1.0)
            //    - Upright rest pose: uprightDot = 1.0 -> falloffWeight = 0.0 (ZERO rest drift!)
            //    - Forward lean 65 deg: chestLocalGrav = (0, -0.42, +0.91) -> hangs FORWARD (+Z) & DOWNWARD (-Y)
            //    - Supine 82 deg: chestLocalGrav = (0, -0.14, -0.99) -> flattens BACKWARD (-Z) & spreads OUTWARD (outSign!)
            //    - Side-lying 75 deg: chestLocalGrav.x = +-0.96 -> sags smoothly toward floor side!
            float uprightDot = Mathf.Clamp(Vector3.Dot(chestLocalGrav, st.restChestLocalGrav), -1f, 1f);
            float postureTilt01 = Mathf.Clamp01(1f - Mathf.Max(0f, uprightDot));
            float gravWeight = Mathf.Lerp(1f, postureTilt01, preset.gravityFalloff);

            // Supine factor: 0 when upright/forward-leaning, rises smoothly to 1 when chest faces ceiling
            float backDot = -Vector3.Dot(chestLocalGrav, restFwd);
            float supineFactor = Mathf.Clamp01((backDot - 0.22f) / 0.65f);
            float supineSmooth = supineFactor * supineFactor * (3f - 2f * supineFactor);

            // Forward-hang factor: rises when chest faces floor (forward lean / prone)
            float fwdDot = Mathf.Clamp01(Vector3.Dot(chestLocalGrav, restFwd));

            // Gravity tip offset target in Chest space:
            //   - Lateral (X): pulls toward gravity.x PLUS strong natural outward flow when supine (outSign = -1 Left, +1 Right)
            //   - Vertical (Y): pulls strictly DOWNWARD with gravity.y (NEVER upward antigravity!)
            //   - Axial (Z): stretches forward on forward lean (+Z) and sinks/flattens backward on supine (-Z)
            float supineOutwardArcMeters = Mathf.Sin(preset.supineOutwardYawDeg * Mathf.Deg2Rad) * len;
            Vector3 gravTipTargetChest = new Vector3(
                (chestLocalGrav.x * 0.048f + outSign * supineSmooth * supineOutwardArcMeters) * gravWeight,
                (chestLocalGrav.y * 0.056f - supineSmooth * 0.008f) * gravWeight,
                (fwdDot * 0.024f - supineSmooth * preset.supineBackwardSinkMeters) * gravWeight
            );

            // 2. VRMSpringBone limb-collider deflection (for arm/leg anti-clipping via shared VRMSpringBoneColliderGroups)
            Vector3 limbCollisionPushChest = Vector3.zero;
            if (proxy != null)
            {
                Vector3 proxyRestDir = st.restProxyLocalRot * Vector3.forward;
                Vector3 proxyCurDir = proxy.localRotation * Vector3.forward;
                Vector3 proxyDelta = (proxyCurDir - proxyRestDir) * len;
                // Only take gentle lateral/collider influence (avoid proxy's immobile=0 world-freeze artifact!)
                limbCollisionPushChest = Vector3.ClampMagnitude(proxyDelta, len * 0.30f) * 0.25f;
            }

            // 3. Coupled 2-stage marshmallow_PB oscillator (Stage 1: PhysBone + Stage 2: Inertia, Immobile = 0.60)
            //    Because (1 - immobile) = 0.40, the breast moves WITH the chest on hops (NEVER pinned in mid-air!)
            //    and then rings freely for 3-5 soft tayuntayun oscillations when the chest decelerates/stops!
            float mobileFactor = Mathf.Clamp01(1f - preset.immobile);
            Vector3 tipOffsetFromChest = breast.localPosition + restFwd * (len * 0.65f);
            Vector3 tangentialAccel = Vector3.Cross(chestLocalAngAccel, tipOffsetFromChest);
            Vector3 totalInertialAccel = chestLocalAccel + tangentialAccel;

            // External acceleration force in Chest space (opposite to chest acceleration, scaled by 1-immobile)
            Vector3 inertialForce = -totalInertialAccel * (mobileFactor * preset.bodyAccelImpulseGain * preset.primaryFrequency * preset.primaryFrequency);

            // Stage 1 spring (PhysBone_L/R: pull=0.04, momentum=1.0 -> soft, bouncy, low damping)
            float w1 = preset.primaryFrequency;
            float z1 = preset.primaryDamping;
            Vector3 stage1Target = gravTipTargetChest + limbCollisionPushChest;
            Vector3 a1 = (stage1Target - st.stage1Offset) * (w1 * w1) - st.stage1Velocity * (2f * z1 * w1) + inertialForce;
            st.stage1Velocity += a1 * dt;
            st.stage1Offset += st.stage1Velocity * dt;
            st.stage1Offset = Vector3.ClampMagnitude(st.stage1Offset, len * 0.68f);

            // Stage 2 spring (Inertia_L/R: pull=0.04, momentum=0.90 -> gelatinous phase-lagged secondary wave)
            Vector3 combinedTipDelta = st.stage1Offset * preset.primarySwingGain;
            if (preset.enableInertiaLayer)
            {
                float w2 = preset.inertiaFrequency;
                float z2 = preset.inertiaDamping;
                Vector3 a2 = (st.stage1Offset - st.inertiaOffset) * (w2 * w2) - st.inertiaVelocity * (2f * z2 * w2);
                st.inertiaVelocity += a2 * dt;
                st.inertiaOffset += st.inertiaVelocity * dt;
                st.inertiaOffset = Vector3.ClampMagnitude(st.inertiaOffset, len * 0.72f);

                // Blend Stage 1 + Stage 2 cleanly (marshmallow_PB Rotation_X/Y/Z blend): both move in-phase with soft overshoot!
                combinedTipDelta = Vector3.Lerp(st.stage1Offset, st.inertiaOffset, Mathf.Clamp01(preset.inertiaBlend)) * preset.primarySwingGain;
            }

            // Convert combined tip displacement into clean Breast_L/R rotation in Chest space
            // (Perpendicular component rotates the breast naturally so TIP moves ~2.5-3.0x more than BASE!)
            Vector3 rotTargetDir = restFwd * len + combinedTipDelta;
            Quaternion primaryPlusInertiaChest = rotTargetDir.sqrMagnitude > 1e-6f
                ? Quaternion.FromToRotation(restFwd, rotTargetDir.normalized)
                : Quaternion.identity;

            Quaternion gravityRotChest = Quaternion.identity; // Already smoothly integrated inside Stage 1/2 gravity target!
            // Smooth posture gravity target so rapid posture flips (e.g. Lean -> Supine) never trigger
            // an inverse-direction parallel translation step spike on the breast root!
            st.smoothedGravTarget = Vector3.Lerp(st.smoothedGravTarget, gravTipTargetChest, 1f - Mathf.Exp(-9f * dt));

            // Keep lateral root translation gentle during supine (rotation drives the smooth circular outward arc
            // so Chest-weighted mid-slope and Breast-weighted tip NEVER shear apart!)
            float nonSupineX = chestLocalGrav.x * 0.048f * gravWeight;
            Vector3 gravityDeltaChest = new Vector3(
                nonSupineX * preset.parallelStrengthX + outSign * supineSmooth * gravWeight * preset.supineOutwardSlideMeters,
                gravTipTargetChest.y * preset.parallelStrengthY,
                (fwdDot * 0.014f - supineSmooth * preset.supineBackwardSinkMeters) * gravWeight
            );
            Vector3 blendedTipDelta = combinedTipDelta;

            // 4. Parallel bone translation (exact marshmallow_PB 007 values: strengthX = 0.50, strengthY = 0.30)
            Vector3 parallelOffsetChest = Vector3.zero;
            if (preset.enableParallelTranslation)
            {
                // Subtract smoothed gravity component so dynamic parallel slide tracks pure bounce inertia
                Vector3 dynamicTipDelta = blendedTipDelta - st.smoothedGravTarget;
                parallelOffsetChest = new Vector3(
                    dynamicTipDelta.x * preset.parallelStrengthX,
                    dynamicTipDelta.y * preset.parallelStrengthY,
                    dynamicTipDelta.z * 0.20f
                );
                parallelOffsetChest = Vector3.ClampMagnitude(parallelOffsetChest, Mathf.Min(preset.maxTranslationMeters, 0.022f));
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
                    float totalPushMeters = (overlap + projectedPressure * 0.45f) * src.pressureMultiplier;

                    if (totalPushMeters > 1e-4f)
                    {
                        Vector3 pushChest = chestBone.InverseTransformDirection(pushDirWorld * totalPushMeters);
                        contactPushChest += pushChest * contactDispGain;
                        float normalizedSquish = Mathf.Clamp01(totalPushMeters / Mathf.Max(0.03f, rigTuning.collisionRadius * 1.35f));
                        contactSquish = Mathf.Max(contactSquish, normalizedSquish * contactSquishGain);
                    }
                }
            }

            // Enforce marshmallow_PB Buffer_Limit: strictly cap backward (-Z) ribcage sink and lateral (X/Y) push
            // so Breast_L/R never folds underneath the upper-chest slope (Breast_L.001 / Chest weight boundary)!
            float maxBack = Mathf.Max(0.004f, preset.maxContactBackwardMeters);
            float maxLat = Mathf.Max(0.005f, preset.maxContactLateralMeters);
            contactPushChest.x = Mathf.Clamp(contactPushChest.x, -maxLat, maxLat);
            contactPushChest.y = Mathf.Clamp(contactPushChest.y, -maxLat, maxLat);
            contactPushChest.z = Mathf.Clamp(contactPushChest.z, -maxBack, maxLat * 0.6f);

            bool wasGrabbed = st.activeGrabber != null;
            if (!grabActiveThisFrame)
            {
                if (wasGrabbed && st.prevGrabOffsetLocal.sqrMagnitude > 1e-6f)
                {
                    // Snap-release rebound kick into Stage 1 & 2 velocity for lively tayuntayun release!
                    st.stage1Velocity -= st.prevGrabOffsetLocal * 16f;
                    st.inertiaVelocity -= st.prevGrabOffsetLocal * 10f;
                }
                st.activeGrabber = null;
                targetGrabChest = Vector3.zero;
            }

            st.grabOffsetLocal = Vector3.Lerp(st.grabOffsetLocal, targetGrabChest, 1f - Mathf.Exp(-preset.grabFollowSpeed * dt));
            st.prevGrabOffsetLocal = st.grabOffsetLocal;

            // Feed gentle impulse back into Stage 1 velocity when pushed for smooth, artifact-free rebound
            if (contactPushChest.sqrMagnitude > 1e-7f)
            {
                st.stage1Velocity += contactPushChest * 2.4f;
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

            // 5b. Self-Limb Anti-Penetration (Model's own UpperArm, LowerArm, Hand, UpperLeg — calibrated to marshmallow_PB 053 + 007!)
            Vector3 selfLimbPushRawChest = Vector3.zero;
            float targetSelfLimbSquish = 0f;
            if (preset.enableSelfLimbCollision && selfLimbColliders != null && selfLimbColliders.Length > 0)
            {
                Vector3 restRootWorld = breast.parent.TransformPoint(st.restLocalPos);
                Vector3 restFwdWorld = breast.parent.TransformDirection(st.restLocalRot * st.localForwardAxis).normalized;
                // Match marshmallow_PB 053 PhysBone collision sphere center (~0.096m forward of root, radius ~0.058m)
                Vector3 probeCenterWorld = restRootWorld + restFwdWorld * (len * 0.58f);
                float probeRadius = Mathf.Max(0.035f, rigTuning.collisionRadius * 0.86f);
                float maxSinglePen = 0f;

                for (int li = 0; li < selfLimbColliders.Length; li++)
                {
                    var limb = selfLimbColliders[li];
                    if (limb.startBone == null || limb.radius <= 1e-4f || limb.pushStrength <= 1e-4f) continue;

                    Vector3 segA, segB;
                    bool isCapsule = limb.endBone != null;
                    if (isCapsule)
                    {
                        Vector3 p0 = limb.startBone.position;
                        Vector3 p1 = limb.endBone.position;
                        segA = Vector3.Lerp(p0, p1, Mathf.Clamp(limb.startFraction, 0f, 0.5f));
                        segB = p1;
                    }
                    else
                    {
                        segA = limb.startBone.TransformPoint(limb.localOffset);
                        segB = segA;
                    }

                    EvaluateLimbProbe(probeCenterWorld, probeRadius, segA, segB, isCapsule, limb.radius, out float pen, out Vector3 dirWorld);
                    if (pen > 1e-4f)
                    {
                        float scaledPen = pen * limb.pushStrength * preset.selfLimbPushGain;
                        if (scaledPen > maxSinglePen) maxSinglePen = scaledPen;
                        Vector3 dirChest = chestBone.InverseTransformDirection(dirWorld);

                        // Envelope resolution: only add the incremental separation not already satisfied along dirChest
                        // (prevents 3x push stacking when collinear UpperArm + LowerArm + Hand touch simultaneously!)
                        float alreadyAlongDir = Vector3.Dot(selfLimbPushRawChest, dirChest);
                        if (scaledPen > alreadyAlongDir)
                        {
                            selfLimbPushRawChest += dirChest * (scaledPen - alreadyAlongDir);
                        }

                        // Compute squish from penetration depth (higher when pressing inward against the ribcage)
                        float inwardDot = Mathf.Clamp01(-Vector3.Dot(dirChest, restFwd));
                        float normPen = Mathf.Clamp01(scaledPen / Mathf.Max(0.035f, rigTuning.collisionRadius * 1.15f));
                        float sq = normPen * (0.55f + 0.55f * inwardDot) * preset.selfLimbSquishGain;
                        if (sq > targetSelfLimbSquish) targetSelfLimbSquish = sq;
                    }
                }

                if (maxSinglePen > 1e-4f)
                {
                    selfLimbPushRawChest = Vector3.ClampMagnitude(selfLimbPushRawChest, maxSinglePen * 1.18f);
                }
            }

            // Smooth self-limb push (fast attack to prevent clipping, smooth release for natural rebound)
            float selfFollowRate = selfLimbPushRawChest.sqrMagnitude >= st.smoothedSelfLimbPush.sqrMagnitude
                ? preset.selfLimbFollowSpeed
                : preset.selfLimbFollowSpeed * 0.65f;
            st.smoothedSelfLimbPush = Vector3.Lerp(st.smoothedSelfLimbPush, selfLimbPushRawChest, 1f - Mathf.Exp(-selfFollowRate * dt));
            st.currentSelfLimbSquish = Mathf.Lerp(st.currentSelfLimbSquish, Mathf.Clamp01(targetSelfLimbSquish), 1f - Mathf.Exp(-16f * dt));

            // Inject subtle rebound velocity into Stage 1 when a pressing self-limb pulls away cleanly
            Vector3 selfLimbDelta = st.smoothedSelfLimbPush - st.prevSelfLimbPush;
            if (st.prevSelfLimbPush.sqrMagnitude > 1e-5f && selfLimbPushRawChest.sqrMagnitude < st.prevSelfLimbPush.sqrMagnitude * 0.5f)
            {
                st.stage1Velocity += selfLimbDelta * 10f;
            }
            st.prevSelfLimbPush = st.smoothedSelfLimbPush;

            // Split self-limb displacement cleanly without double-counting:
            //   rootShare goes to Buffer_Limit-clamped root slide, (1 - rootShare) goes to arc rotation!
            float rootShare = Mathf.Clamp01(preset.selfLimbRootShare);
            Vector3 selfLimbRootPushChest = st.smoothedSelfLimbPush * rootShare;
            float maxSelfBack = Mathf.Max(0.006f, preset.maxSelfLimbBackwardMeters);
            float maxSelfLat = Mathf.Max(0.006f, preset.maxSelfLimbLateralMeters);
            selfLimbRootPushChest.x = Mathf.Clamp(selfLimbRootPushChest.x, -maxSelfLat, maxSelfLat);
            selfLimbRootPushChest.y = Mathf.Clamp(selfLimbRootPushChest.y, -maxSelfLat, maxSelfLat);
            selfLimbRootPushChest.z = Mathf.Clamp(selfLimbRootPushChest.z, -maxSelfBack, maxSelfLat * 0.7f);

            Quaternion selfLimbRotChest = Quaternion.identity;
            if (st.smoothedSelfLimbPush.sqrMagnitude > 1e-7f)
            {
                Vector3 transversePush = st.smoothedSelfLimbPush - restFwd * Vector3.Dot(st.smoothedSelfLimbPush, restFwd);
                Vector3 rotTipTarget = restFwd * len + transversePush * (1f - rootShare);
                if (rotTipTarget.sqrMagnitude > 1e-6f)
                {
                    selfLimbRotChest = Quaternion.FromToRotation(restFwd, rotTipTarget.normalized);
                    float selfAng = Quaternion.Angle(Quaternion.identity, selfLimbRotChest);
                    if (selfAng > preset.selfLimbMaxAngleDeg)
                    {
                        selfLimbRotChest = Quaternion.RotateTowards(Quaternion.identity, selfLimbRotChest, preset.selfLimbMaxAngleDeg);
                    }
                }
            }

            // Combine rotations and translations
            Vector3 restPosOffset = rigTuning.restLocalPositionOffsetL;
            if (!isLeft) restPosOffset.x = -restPosOffset.x;

            totalPosOffsetChest = restPosOffset + parallelOffsetChest + gravityDeltaChest + contactPushChest + selfLimbRootPushChest + st.grabOffsetLocal;
            float supinePosAllowance = supineSmooth * gravWeight * (preset.supineBackwardSinkMeters + preset.supineOutwardSlideMeters);
            float selfLimbPosAllowance = st.smoothedSelfLimbPush.sqrMagnitude > 1e-7f ? Mathf.Max(maxSelfBack, maxSelfLat) : 0f;
            float maxTotalPos = preset.maxTranslationMeters + supinePosAllowance + selfLimbPosAllowance + (enableGrab ? preset.maxGrabPullMeters : maxLat * 0.5f);
            totalPosOffsetChest = Vector3.ClampMagnitude(totalPosOffsetChest, maxTotalPos);
            // Hard Buffer_Limit guard on backward (-Z) sink during hand/self-limb contact, while allowing smooth supine gravity flattening!
            float maxBackwardZ = Mathf.Max(maxBack * 1.25f, st.smoothedSelfLimbPush.sqrMagnitude > 1e-7f ? maxSelfBack : 0f) + supineSmooth * gravWeight * preset.supineBackwardSinkMeters;
            if (totalPosOffsetChest.z < -maxBackwardZ)
            {
                totalPosOffsetChest.z = -maxBackwardZ;
            }

            // Convert contact push into smooth deflection tilt in Chest space (avoids sharp upper-slope crease)
            Quaternion contactRotChest = Quaternion.Euler(
                Mathf.Clamp(-contactPushChest.y * 210f, -12f, 12f),
                Mathf.Clamp(contactPushChest.x * 210f, -12f, 12f),
                0f
            );

            // All delta rotations are consistently expressed in CHEST local space!
            totalRotDeltaLocal = primaryPlusInertiaChest * gravityRotChest * contactRotChest * selfLimbRotChest * grabRotLocal;

            // 6. Optional secondary tip flex (disabled for Milltina because Breast_L.001 weights collarbone skin, not tip)
            tipFlexDeltaChest = Quaternion.identity;

            // Smoothly damp contact squish & stretch separately from supine gravity flattening (MPB_L_Scale.anim matched!)
            float supineBlend = supineSmooth * gravWeight;
            float leanStretch = fwdDot * gravWeight * 0.25f;
            float velStretch = Mathf.Clamp01(st.stage1Velocity.magnitude * 0.40f) * 0.22f;
            float motionStretch = Mathf.Clamp01(blendedTipDelta.magnitude / Mathf.Max(0.02f, preset.maxTranslationMeters)) * 0.25f + velStretch + leanStretch;
            float grabStretch = Mathf.Clamp01(st.grabOffsetLocal.magnitude / Mathf.Max(0.01f, preset.maxGrabPullMeters)) * 0.5f;
            float targetContactSquish = Mathf.Clamp01(contactSquish);
            st.currentSquish = Mathf.Lerp(st.currentSquish, targetContactSquish, 1f - Mathf.Exp(-14f * dt));

            finalScale = st.restLocalScale;
            if (preset.enableVolumeSquish)
            {
                // 1. Gentle hand contact squish (strictly capped at maxSquishScale=0.14 for zero upper-slope distortion)
                finalScale = ApplyVolumeSquish(finalScale, st.currentSquish, st.localForwardAxis);

                // 1b. Self-limb compression squish (arm squeeze / forearm cross / self-hand press)
                if (st.currentSelfLimbSquish > 1e-4f)
                {
                    float selfSq = Mathf.Clamp(st.currentSelfLimbSquish * preset.maxSelfLimbSquishScale, 0f, preset.maxSelfLimbSquishScale);
                    float compress = Mathf.Max(0.68f, 1f - selfSq);
                    float expand = 1f + selfSq * preset.volumePreserveRatio;
                    finalScale = ApplyAxisScale(finalScale, st.localForwardAxis, compress, expand);
                }

                // 2. Supine gravity flattening + outward radial spread (matched to MPB_L_Scale.anim: axial ~0.76x, radial ~1.20x!)
                if (supineBlend > 1e-4f)
                {
                    float axialFlat = Mathf.Max(0.70f, 1f - supineBlend * preset.supineAxialFlatten);
                    float radialWide = 1f + supineBlend * preset.supineRadialSpread;
                    finalScale = ApplyAxisScale(finalScale, st.localForwardAxis, axialFlat, radialWide);
                }

                // 3. Motion / forward-lean / grab stretch (suppressed when squished or lying supine)
                float stretchFade = 1f - Mathf.Clamp01(Mathf.Max(Mathf.Max(st.currentSquish, st.currentSelfLimbSquish) * 1.5f, supineBlend));
                float stretch = Mathf.Clamp((motionStretch * stretchFade + grabStretch) * preset.maxStretchScale, 0f, preset.maxStretchScale);
                if (stretch > 1e-4f)
                {
                    float radialShrink = 1f / Mathf.Sqrt(1f + stretch * preset.volumePreserveRatio);
                    finalScale = ApplyAxisScale(finalScale, st.localForwardAxis, 1f + stretch, radialShrink);
                }
            }

            predictedTipWorld = breastCenterWorld + chestBone.TransformDirection(totalPosOffsetChest);
        }

        private static void EvaluateLimbProbe(
            Vector3 probeWorld,
            float probeRadius,
            Vector3 segA,
            Vector3 segB,
            bool isCapsule,
            float limbRadius,
            out float penetration,
            out Vector3 pushDirWorld)
        {
            Vector3 closest = segA;
            if (isCapsule)
            {
                Vector3 ab = segB - segA;
                float lenSq = ab.sqrMagnitude;
                if (lenSq > 1e-8f)
                {
                    float t = Mathf.Clamp01(Vector3.Dot(probeWorld - segA, ab) / lenSq);
                    closest = segA + ab * t;
                }
            }
            Vector3 diff = probeWorld - closest;
            float dist = diff.magnitude;
            float combined = probeRadius + limbRadius;
            if (dist < combined && dist > 1e-5f)
            {
                penetration = combined - dist;
                pushDirWorld = diff / dist;
            }
            else
            {
                penetration = 0f;
                pushDirWorld = Vector3.zero;
            }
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
            Transform breastTip,
            ref BreastRuntimeState st,
            bool isLeft,
            Vector3 posOffsetChest,
            Quaternion rotDeltaChest,
            Quaternion tipFlexDeltaChest,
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

            // Clamp dynamic squish/stretch RELATIVE to st.restLocalScale so bone-scaled body variants
            // (e.g., PlusXL 1.40/1.20/1.40) keep their exact rest proportions during physics!
            breast.localScale = new Vector3(
                Mathf.Clamp(scale.x, st.restLocalScale.x * 0.80f, st.restLocalScale.x * 1.16f),
                Mathf.Clamp(scale.y, st.restLocalScale.y * 0.80f, st.restLocalScale.y * 1.16f),
                Mathf.Clamp(scale.z, st.restLocalScale.z * 0.80f, st.restLocalScale.z * 1.16f)
            );

            // Keep child bone scale strictly uniform (1,1,1) so Breast_L and Breast_L.001 share one continuous
            // curve across the mid-to-tip weight boundary without introducing rotated-axis shear!
            if (breastTip != null && breastTip.parent == breast)
            {
                breastTip.localScale = Vector3.one;
            }

            // Apply secondary delayed tip flex onto child tip bone (Breast_L.001 / Breast_R.001)
            if (breastTip != null && preset.enableTipSecondaryFlex)
            {
                Quaternion breastToChest = Quaternion.Inverse(chestBone.rotation) * breast.rotation;
                Quaternion tipDeltaInBreast = Quaternion.Inverse(breastToChest) * tipFlexDeltaChest * breastToChest;
                breastTip.localRotation = tipDeltaInBreast * st.restTipLocalRot;
            }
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
