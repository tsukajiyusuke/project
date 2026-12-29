using System.Collections.Generic;
using UnityEngine;
using VRM;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Runs all UniVRM VRMSpringBone components on this character deterministically at
    /// DefaultExecutionOrder(11800) — AFTER all partner posture controllers [11400..11435]
    /// and SelfHandBreastRigController [11500], and right BEFORE SoftBodyBreastController [12000].
    ///
    /// Eliminates PlayMode hair jitter at all speeds (especially 0 BPM) via:
    ///   1. Fixed-timestep (60 Hz) Verlet stepping so UniVRM's un-normalized Verlet integrator
    ///      never pumps energy from variable PlayMode frame times (60/72/90/120/144 Hz).
    ///   2. Smooth Quaternion.Slerp visual interpolation between previous and current fixed steps.
    ///   3. Stationary rest-damping on non-breast spring chains (hair/twintails/ears): when Head & Chest
    ///      stay completely stationary (e.g. 0 BPM), smoothly ramps drag to settle collider micro-bounce
    ///      to 0.000 deg and restores exact original drag immediately upon any movement.
    /// </summary>
    [DefaultExecutionOrder(11800)]
    public class VrmSpringBoneLateDriver : MonoBehaviour
    {
        [Tooltip("Fixed simulation timestep for UniVRM Verlet stability (default 1/60s).")]
        [SerializeField] private float fixedStepSec = 1f / 60f;
        [Tooltip("Maximum fixed substeps per render frame to prevent spiral-of-death on hitches.")]
        [SerializeField] private int maxSubStepsPerFrame = 3;
        [Tooltip("Time (seconds) Head & Chest must stay stationary before ramping hair rest damping (0 BPM).")]
        [SerializeField] private float stationaryDelaySec = 0.25f;
        [Tooltip("Time (seconds) to smoothly damp hair micro-bounce to 0 deg once stationary.")]
        [SerializeField] private float stationaryRampSec = 0.35f;
        [Tooltip("Maximum angular change (degrees) per 60Hz fixed step on non-breast hair bones so arm/body collisions glide smoothly instead of snapping/bouncing.")]
        [SerializeField] private float hairAngularStepLimitDeg = 9.5f;

        private sealed class ManagedSpring
        {
            public VRMSpringBone component;
            public VRMSpringBone.SpringBoneUpdateType originalType;
            public float originalDrag;
            public float originalStiffness;
            public float originalGravityPower;
            public Vector3 originalGravityDir;
            public bool isBreastProxy;
            public bool isKirihaBackOrTail;
            public bool isKurageBack;
            public bool isKurageSideLow;
            public bool isKiriha25Side;
            public bool isKirihaSide;
            public bool isDefaultTwinTails;
            public bool isLiliaShawl;
            public bool isLiliaRobe;
            public bool isLiliaRibbons;
            public float lateralSideSign;
            public bool postureOverrideActive;
            public Transform[] chainBones;
            public Quaternion[] restLocalRots;
            public Quaternion[] prevLocalRots;
            public Quaternion[] currLocalRots;
            public bool hasSnapshots;
            public int initDampSteps;
        }

        private readonly List<ManagedSpring> _springs = new List<ManagedSpring>(8);
        private Animator _animator;
        private AllFoursUpperBodyPostureController _allFoursCtrl;
        private SeizaSupinePartnerController _seizaCtrl;
        private ForearmLegGrabPartnerController _forearmCtrl;
        private SupineStraddlePartnerController _supineCtrl;
        private SelfHandBreastRigController _handRig;
        private NeckLengthController _neckLength;
        private Transform _headT;
        private Transform _chestT;
        private Transform _hipsT;
        private Transform _lLowerLegT;
        private Transform _rLowerLegT;
        private Transform _lFootT;
        private Transform _rFootT;
        private Transform _lToesT;
        private Transform _rToesT;
        private Transform _liliaRobeFrillRootL;
        private Transform _liliaRobeFrillRootR;
        private Transform _liliaRibbonRootL;
        private Transform _liliaRibbonRootR;
        private Vector3 _liliaRibbonRestPosL;
        private Vector3 _liliaRibbonRestPosR;
        private Transform[] _liliaFrillBones = System.Array.Empty<Transform>();
        private Vector3[] _liliaFrillRestLocalPos = System.Array.Empty<Vector3>();
        private Quaternion[] _liliaFrillRestLocalRots = System.Array.Empty<Quaternion>();
        private Vector3[] _liliaFrillLocalSamplePts = System.Array.Empty<Vector3>();
        private float[] _liliaFrillSampleRadii = System.Array.Empty<float>();
        private bool _liliaFrillOverrideActive;
        private bool _hasPrevKinematics;
        private Vector3 _prevHeadPos;
        private Quaternion _prevHeadRot = Quaternion.identity;
        private Vector3 _prevChestPos;
        private Quaternion _prevChestRot = Quaternion.identity;
        private float _stationaryElapsedSec;
        private float _accumulatorSec;
        private bool _captured;
        private int _motionSpeedHash;
        private bool _hasMotionSpeedParam;

        public float StationaryBlend01 { get; private set; }
        public int ManagedHairBoneCount { get; private set; }
        public float LastKinematicsPosDeltaMm { get; private set; }
        public float LastKinematicsRotDeltaDeg { get; private set; }
        public bool LastAnimatorPaused { get; private set; }
        /// <summary>
        /// When true (set by MotionTransitionPoseBlender during same-scene blends), StepDriver steps only
        /// breast SoftBody proxies at [11800] and defers non-breast hair stepping to StepHairPostBlend()
        /// after MotionTransitionPoseBlender [12550] blends Head/Chest/Arms so hair never whips or flickers!
        /// </summary>
        public bool DeferHairStepToPostBlend { get; set; }

        private void OnEnable()
        {
            if (!Application.isPlaying) return;
            CaptureAndSwitchToManual(forceSetup: false);
        }

        private void OnDisable()
        {
            if (!Application.isPlaying) return;
            RestoreOriginalSettings();
        }

        private void OnDestroy()
        {
            if (!Application.isPlaying) return;
            RestoreOriginalSettings();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying) return;
            StepDriver(Time.deltaTime);
        }

        /// <summary>
        /// Deterministic step usable in both PlayMode LateUpdate and batchmode verification.
        /// </summary>
        public void StepDriver(float rawDeltaTime, bool forceSetupIfUncaptured = false)
        {
            if (!_captured)
                CaptureAndSwitchToManual(forceSetupIfUncaptured);
            if (_neckLength == null)
                _neckLength = GetComponent<NeckLengthController>();
            if (_neckLength != null && _neckLength.isActiveAndEnabled)
                _neckLength.ApplyNeckLength();
            if (_springs.Count == 0) return;

            float dt = Mathf.Clamp(rawDeltaTime, 0f, 0.05f);
            float step = Mathf.Clamp(fixedStepSec, 1f / 120f, 1f / 30f);

            // 1. Track Head & Chest stillness (detects 0 BPM / paused pose cleanly without needing UI references)
            UpdateStationaryState(dt);
            SyncPostureHairGravity();

            // 2a. Step breast SoftBody proxy directly at frame dt (zero accumulator phase lag with hand/finger contact rigs)
            if (dt > 0f)
            {
                for (int i = 0; i < _springs.Count; i++)
                {
                    ManagedSpring ms = _springs[i];
                    if (ms.isBreastProxy && ms.component != null && ms.component.isActiveAndEnabled)
                        ms.component.ManualUpdate(dt);
                }
            }

            if (DeferHairStepToPostBlend)
                return;

            StepHairInternal(dt, step);
        }

        /// <summary>
        /// Steps non-breast hair VRMSpringBones strictly AFTER MotionTransitionPoseBlender [12550] finishes
        /// smoothly blending Milltina's Head/Chest/Arms so hair sees smooth motion with zero 1-frame flicker.
        /// </summary>
        public void StepHairPostBlend(float rawDeltaTime)
        {
            if (!_captured || _springs.Count == 0) return;
            float dt = Mathf.Clamp(rawDeltaTime, 0f, 0.05f);
            float step = Mathf.Clamp(fixedStepSec, 1f / 120f, 1f / 30f);
            StepHairInternal(dt, step);
            ApplyPostIkLapClothGuards();
        }

        private void StepHairInternal(float dt, float step)
        {
            // 2b. Step non-breast hair UniVRM Verlet ONLY at exact constant fixedStepSec (eliminates variable-dt energy pumping!)
            _accumulatorSec += dt;
            int subSteps = 0;
            int maxSteps = Mathf.Clamp(maxSubStepsPerFrame, 1, 6);

            // Ensure initial snapshots exist on frame 0 for ACTIVE non-breast hair springs only (inactive hairstyles must NOT keep triggering init!)
            bool needInitStep = false;
            for (int i = 0; i < _springs.Count; i++)
            {
                ManagedSpring ms = _springs[i];
                if (!ms.isBreastProxy && ms.component != null && ms.component.isActiveAndEnabled && !ms.hasSnapshots)
                {
                    needInitStep = true;
                    break;
                }
            }

            if (needInitStep)
            {
                RunSingleFixedStep(step);
                _accumulatorSec = Mathf.Repeat(_accumulatorSec, step);
            }
            else
            {
                while (_accumulatorSec >= step && subSteps < maxSteps)
                {
                    _accumulatorSec -= step;
                    RunSingleFixedStep(step);
                    subSteps++;
                }
                if (_accumulatorSec >= step)
                    _accumulatorSec = step * 0.999f;
            }

            // 3. Apply smooth interpolated rotations between prev and curr fixed steps (or exact settled pose at 0 BPM)
            float alpha = Mathf.Clamp01(_accumulatorSec / step);
            for (int i = 0; i < _springs.Count; i++)
            {
                ManagedSpring ms = _springs[i];
                if (ms.isBreastProxy || !ms.hasSnapshots || ms.component == null || !ms.component.isActiveAndEnabled) continue;

                // When fully settled in stationary rest (0 BPM), hold exact settled rotation so hair is 0.000 deg still!
                float useAlpha = (StationaryBlend01 >= 0.99f) ? 1f : alpha;
                Transform[] bones = ms.chainBones;
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    Transform bt = bones[bi];
                    if (bt == null) continue;
                    bt.localRotation = Quaternion.Slerp(ms.prevLocalRots[bi], ms.currLocalRots[bi], useAlpha);
                }
            }
        }

        private void RunSingleFixedStep(float step)
        {
            float stepLimitDeg = hairAngularStepLimitDeg > 0.1f ? hairAngularStepLimitDeg : 9.5f;
            for (int i = 0; i < _springs.Count; i++)
            {
                ManagedSpring ms = _springs[i];
                if (ms.isBreastProxy || ms.component == null || !ms.component.isActiveAndEnabled) continue;

                bool isInit = !ms.hasSnapshots;
                Transform[] bones = ms.chainBones;
                if (!isInit)
                {
                    // Shift previous step & restore last simulated pose before stepping Verlet
                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        ms.prevLocalRots[bi] = ms.currLocalRots[bi];
                        if (bones[bi] != null)
                            bones[bi].localRotation = ms.currLocalRots[bi];
                    }
                }

                // Freeze hair micro-bounce once fully settled at 0 BPM; otherwise smoothly ramp drag up to rest
                if (StationaryBlend01 >= 0.99f && !isInit)
                {
                    // Hold settled pose (prev == curr) — zero collider micro-chatter while stationary!
                    continue;
                }

                // Preserve SupineSpringBoneFloorGuard's elevated drag (>= 0.65) in Supine so high-damping bed drape
                // is never overwritten back down to standing drag (e.g. 0.14 on Default TwinTails)!
                float baseDrag = SupineSpringBoneFloorGuard.IsActive
                    ? Mathf.Max(ms.originalDrag, ms.component.m_dragForce)
                    : ms.originalDrag;
                if (isInit)
                    ms.initDampSteps = 2;
                if (!SupineSpringBoneFloorGuard.IsActive && ms.initDampSteps > 0)
                {
                    ms.component.m_dragForce = Mathf.Max(baseDrag, 0.95f);
                    ms.initDampSteps--;
                }
                else
                {
                    ms.component.m_dragForce = Mathf.Lerp(baseDrag, 0.94f, StationaryBlend01);
                }
                ms.component.ManualUpdate(step);

                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] == null) continue;
                    Quaternion r = bones[bi].localRotation;
                    if (!isInit)
                    {
                        float stepAngle = Quaternion.Angle(ms.currLocalRots[bi], r);
                        if (stepAngle > stepLimitDeg)
                        {
                            r = Quaternion.Slerp(ms.currLocalRots[bi], r, stepLimitDeg / stepAngle);
                            bones[bi].localRotation = r;
                        }
                    }
                    ms.currLocalRots[bi] = r;
                    if (isInit)
                        ms.prevLocalRots[bi] = r;
                }
                ms.hasSnapshots = true;
            }
        }

        private void UpdateStationaryState(float dt)
        {
            if (_animator == null)
            {
                _animator = GetComponentInChildren<Animator>(true);
                _motionSpeedHash = Animator.StringToHash("MotionSpeed");
                _hasMotionSpeedParam = false;
                if (_animator != null)
                {
                    foreach (var p in _animator.parameters)
                    {
                        if (p.type == AnimatorControllerParameterType.Float && p.nameHash == _motionSpeedHash)
                        {
                            _hasMotionSpeedParam = true;
                            break;
                        }
                    }
                }
            }
            if (_animator != null && _animator.isHuman)
            {
                if (_headT == null) _headT = _animator.GetBoneTransform(HumanBodyBones.Head);
                if (_chestT == null) _chestT = _animator.GetBoneTransform(HumanBodyBones.Chest);
                if (_hipsT == null) _hipsT = _animator.GetBoneTransform(HumanBodyBones.Hips);
            }
            if (_allFoursCtrl == null)
                _allFoursCtrl = GetComponentInChildren<AllFoursUpperBodyPostureController>(true);
            if (_supineCtrl == null)
                _supineCtrl = GetComponentInChildren<SupineStraddlePartnerController>(true);
            if (_handRig == null)
                _handRig = GetComponentInChildren<SelfHandBreastRigController>(true);

            bool animatorPaused = _hasMotionSpeedParam && _animator != null &&
                                  !_animator.IsInTransition(0) &&
                                  Mathf.Abs(_animator.GetFloat(_motionSpeedHash)) <= 0.001f;
            LastAnimatorPaused = animatorPaused;

            if (_headT == null && _chestT == null && !animatorPaused)
            {
                StationaryBlend01 = 0f;
                return;
            }

            Vector3 hPos = _headT != null ? _headT.position : Vector3.zero;
            Quaternion hRot = _headT != null ? _headT.rotation : Quaternion.identity;
            Vector3 cPos = _chestT != null ? _chestT.position : Vector3.zero;
            Quaternion cRot = _chestT != null ? _chestT.rotation : Quaternion.identity;

            if (_hasPrevKinematics)
            {
                float posDelta = Mathf.Max(
                    Vector3.Distance(hPos, _prevHeadPos),
                    Vector3.Distance(cPos, _prevChestPos));
                float rotDelta = Mathf.Max(
                    Quaternion.Angle(hRot, _prevHeadRot),
                    Quaternion.Angle(cRot, _prevChestRot));
                LastKinematicsPosDeltaMm = posDelta * 1000f;
                LastKinematicsRotDeltaDeg = rotDelta;

                bool isStill = animatorPaused
                    ? (posDelta < 0.0008f && rotDelta < 0.20f)
                    : (posDelta < 0.0004f && rotDelta < 0.15f);
                if (isStill)
                {
                    _stationaryElapsedSec += dt;
                    float rampIn = Mathf.Max(0.05f, stationaryRampSec);
                    StationaryBlend01 = Mathf.Clamp01((_stationaryElapsedSec - stationaryDelaySec) / rampIn);
                }
                else
                {
                    // Instant wake-up the moment any motion resumes!
                    _stationaryElapsedSec = 0f;
                    StationaryBlend01 = 0f;
                    if (!SupineSpringBoneFloorGuard.IsActive)
                    {
                        for (int i = 0; i < _springs.Count; i++)
                        {
                            ManagedSpring ms = _springs[i];
                            if (!ms.isBreastProxy && ms.component != null)
                                ms.component.m_dragForce = ms.originalDrag;
                        }
                    }
                }
            }

            _prevHeadPos = hPos;
            _prevHeadRot = hRot;
            _prevChestPos = cPos;
            _prevChestRot = cRot;
            _hasPrevKinematics = true;
        }

        private void SyncPostureHairGravity()
        {
            if (_allFoursCtrl == null)
                _allFoursCtrl = GetComponentInChildren<AllFoursUpperBodyPostureController>(true);
            if (_seizaCtrl == null)
                _seizaCtrl = GetComponentInChildren<SeizaSupinePartnerController>(true);
            if (_forearmCtrl == null)
                _forearmCtrl = GetComponentInChildren<ForearmLegGrabPartnerController>(true);
            if (_supineCtrl == null)
                _supineCtrl = GetComponentInChildren<SupineStraddlePartnerController>(true);
            if (_handRig == null)
                _handRig = GetComponentInChildren<SelfHandBreastRigController>(true);

            // Preserve SupineSpringBoneFloorGuard (user-approved 3.5/10 supine bed drape) 100% untouched!
            bool isSupine = SupineSpringBoneFloorGuard.IsActive ||
                            (_supineCtrl != null && _supineCtrl.SupineStraddleActive) ||
                            (_handRig != null && _handRig.IsSupineFloorGuardActive);
            if (isSupine)
            {
                if (!SupineSpringBoneFloorGuard.IsActive)
                {
                    RestorePostureHairOverrides();
                }
                else
                {
                    for (int i = 0; i < _springs.Count; i++)
                    {
                        ManagedSpring ms = _springs[i];
                        if (ms != null) ms.postureOverrideActive = false;
                    }
                }
                return;
            }

            bool allFoursNow = _allFoursCtrl != null && (_allFoursCtrl.allFoursActive || _allFoursCtrl.HasActiveAllFoursStates);
            bool isSeizaLap = _seizaCtrl != null && _seizaCtrl.SeizaPartnerActive;
            bool isForearmLap = _forearmCtrl != null && _forearmCtrl.ForearmLegGrabActive;
            bool isLapNow = !allFoursNow && (isSeizaLap || isForearmLap);
            int lapMotionIdx = isSeizaLap ? _seizaCtrl.ActiveMotionIndex : -1;
            bool isLapM3to8 = !allFoursNow && ((isSeizaLap && lapMotionIdx >= 2) || isForearmLap);

            Vector3 backDir;
            if (allFoursNow)
            {
                backDir = (_hipsT != null && _chestT != null)
                    ? (_hipsT.position - _chestT.position)
                    : -transform.forward;
            }
            else
            {
                backDir = _chestT != null ? -_chestT.forward : -transform.forward;
            }
            backDir.y = 0f;
            if (backDir.sqrMagnitude < 1e-4f) backDir = -transform.forward;
            backDir.y = 0f;
            if (backDir.sqrMagnitude < 1e-4f) backDir = Vector3.back;
            backDir.Normalize();

            Vector3 rightDir = _chestT != null ? _chestT.right : transform.right;
            rightDir.y = 0f;
            if (rightDir.sqrMagnitude < 1e-4f) rightDir = transform.right;
            rightDir.y = 0f;
            if (rightDir.sqrMagnitude < 1e-4f) rightDir = Vector3.right;
            rightDir.Normalize();

            // Posture-aware gravity vectors:
            //   - Upright (Lap / Kneel / Kneel B): PURE vertical Vector3.down (0 deg backward lift!) so back hair
            //     and side hair tips hang naturally downward instead of flaring/standing up unnaturally behind the head.
            //   - AllFours (leaning ~90 deg forward): gentle downward-back vector (~32 deg back on back/tail, ~22 deg
            //     on side), and stronger backward sweep (~57 deg back along spine) on Kurage_Back so its 55cm strands
            //     drape cleanly over/behind her shoulders instead of dropping through her shoulders & upper arms!
            Vector3 afBackGrav = (backDir * 0.54f + Vector3.down * 0.842f).normalized;
            Vector3 afKurageBackGrav = (backDir * 0.84f + Vector3.down * 0.542f).normalized;
            Vector3 afSideGrav = (backDir * 0.36f + Vector3.down * 0.933f).normalized;
            Vector3 afTwinGrav = (backDir * 0.12f + Vector3.down * 0.993f).normalized;
            // Kurage_Back roots sit close to the spine/neck center (Y=+0.016); keep a gentle 15 deg downward-back
            // drape in upright poses so long strands stay cleanly behind the chest collider without ever lifting up!
            Vector3 upKurageBackGrav = (backDir * 0.26f + Vector3.down * 0.966f).normalized;

            for (int i = 0; i < _springs.Count; i++)
            {
                ManagedSpring ms = _springs[i];
                if (ms == null || ms.component == null) continue;

                // Strictly scoped Scene_Lap drape tuning for Lilia Mare cape (Shawl), Robe, and sleeve Ribbons:
                // softens stiffness and drapes naturally backward over Milltina's shoulders/hips so cloth flows
                // smoothly over the partner's thighs and rests atop the bed instead of piercing downward.
                if (ms.isLiliaShawl || ms.isLiliaRobe || ms.isLiliaRibbons)
                {
                    if (isLapNow)
                    {
                        ms.postureOverrideActive = true;
                        if (ms.isLiliaShawl)
                        {
                            ms.component.m_gravityDir = (backDir * 0.72f + Vector3.down * 0.694f).normalized;
                            ms.component.m_gravityPower = 0.64f;
                            ms.component.m_stiffnessForce = 0.34f;
                        }
                        else if (ms.isLiliaRobe)
                        {
                            ms.component.m_gravityDir = (backDir * 0.76f + Vector3.down * 0.650f).normalized;
                            ms.component.m_gravityPower = 0.58f;
                            ms.component.m_stiffnessForce = 0.34f;
                        }
                        else // LiliaMare_Ribbons
                        {
                            ms.component.m_gravityDir = (backDir * 0.62f + Vector3.down * 0.785f).normalized;
                            ms.component.m_gravityPower = 0.56f;
                            ms.component.m_stiffnessForce = 0.36f;
                        }
                    }
                    else if (ms.postureOverrideActive)
                    {
                        ms.component.m_stiffnessForce = ms.originalStiffness;
                        ms.component.m_gravityPower = ms.originalGravityPower;
                        ms.component.m_gravityDir = ms.originalGravityDir;
                        ms.postureOverrideActive = false;
                    }
                    continue;
                }

                if (!ms.isKirihaBackOrTail && !ms.isKurageBack && !ms.isKurageSideLow && !ms.isKiriha25Side && !ms.isKirihaSide && !ms.isDefaultTwinTails) continue;

                ms.postureOverrideActive = true;
                if (allFoursNow)
                {
                    if (ms.isKurageBack)
                    {
                        ms.component.m_gravityDir = afKurageBackGrav;
                        ms.component.m_gravityPower = Mathf.Max(ms.originalGravityPower, 0.76f);
                        ms.component.m_stiffnessForce = Mathf.Min(ms.originalStiffness, 0.30f);
                    }
                    else if (ms.isKirihaBackOrTail)
                    {
                        ms.component.m_gravityDir = afBackGrav;
                        ms.component.m_gravityPower = Mathf.Max(ms.originalGravityPower, 0.50f);
                        ms.component.m_stiffnessForce = Mathf.Max(ms.originalStiffness, 0.85f);
                    }
                    else if (ms.isKirihaSide || ms.isKurageSideLow || ms.isKiriha25Side)
                    {
                        ms.component.m_gravityDir = afSideGrav;
                        ms.component.m_gravityPower = Mathf.Max(ms.originalGravityPower, 0.42f);
                        ms.component.m_stiffnessForce = ms.originalStiffness;
                    }
                    else // Default Hair_TwinTails: gentle downward hang without excessive backward push
                    {
                        ms.component.m_gravityDir = afTwinGrav;
                        ms.component.m_gravityPower = Mathf.Max(ms.originalGravityPower, 0.58f);
                        ms.component.m_stiffnessForce = Mathf.Min(ms.originalStiffness, 0.30f);
                    }
                }
                else
                {
                    if (ms.isKurageBack)
                    {
                        // Kurage_Back has 55cm chains rooted under Head near spine center: when Head tilts upward
                        // (~54 deg in Kneel), high stiffness pulls rest-pose chains straight forward through Chest!
                        // Keep stiffness low (0.22) so gentle downward-back gravity (0.72) always wins and keeps
                        // every back strand hanging cleanly behind the chest collider without ever lifting up.
                        ms.component.m_gravityDir = upKurageBackGrav;
                        ms.component.m_gravityPower = Mathf.Max(ms.originalGravityPower, 0.72f);
                        ms.component.m_stiffnessForce = Mathf.Min(ms.originalStiffness, 0.22f);
                    }
                    else if (ms.isKurageSideLow)
                    {
                        if (isLapNow && Mathf.Abs(ms.lateralSideSign) > 0.5f)
                        {
                            // In Lap (膝上), tuck Kurage's long lower side locks smoothly down & slightly back
                            // past the outer flank of the breasts (gentle 8 deg outward clearance so side L.003
                            // never snags/curls on top of the breast dome, and 93% downward gravity so zero floating!).
                            Vector3 outDir = rightDir * ms.lateralSideSign;
                            if (isLapM3to8)
                            {
                                ms.component.m_gravityDir = (outDir * 0.14f + backDir * 0.34f + Vector3.down * 0.930f).normalized;
                                ms.component.m_gravityPower = Mathf.Max(ms.originalGravityPower, 0.84f);
                                ms.component.m_stiffnessForce = Mathf.Min(ms.originalStiffness, 0.14f);
                            }
                            else
                            {
                                ms.component.m_gravityDir = (outDir * 0.14f + backDir * 0.32f + Vector3.down * 0.937f).normalized;
                                ms.component.m_gravityPower = Mathf.Max(ms.originalGravityPower, 0.84f);
                                ms.component.m_stiffnessForce = Mathf.Min(ms.originalStiffness, 0.14f);
                            }
                        }
                        else
                        {
                            ms.component.m_gravityDir = Vector3.down;
                            ms.component.m_gravityPower = Mathf.Max(ms.originalGravityPower, 0.45f);
                            ms.component.m_stiffnessForce = Mathf.Min(ms.originalStiffness, 0.52f);
                        }
                    }
                    else if (ms.isKiriha25Side)
                    {
                        if (isLapM3to8 && Mathf.Abs(ms.lateralSideSign) > 0.5f)
                        {
                            // Strictly scoped to Kiriha25 (シルキーロング) across Lap M3..M8:
                            // Tuck side strands smoothly down & back along the outer shoulders/ribs (92% downward
                            // gravity, gentle 6 deg outward clearance) so they clear breasts & arms with ZERO
                            // sideways floating, ZERO forward dangle, and ZERO UpperArm clipping!
                            Vector3 outDir = rightDir * ms.lateralSideSign;
                            ms.component.m_gravityDir = (outDir * 0.10f + backDir * 0.38f + Vector3.down * 0.920f).normalized;
                            ms.component.m_gravityPower = Mathf.Max(ms.originalGravityPower, 0.84f);
                            ms.component.m_stiffnessForce = Mathf.Min(ms.originalStiffness, 0.14f);
                        }
                        else
                        {
                            ms.component.m_gravityDir = Vector3.down;
                            ms.component.m_gravityPower = Mathf.Max(ms.originalGravityPower, 0.45f);
                            ms.component.m_stiffnessForce = Mathf.Min(ms.originalStiffness, 0.52f);
                        }
                    }
                    else if (ms.isKirihaBackOrTail)
                    {
                        ms.component.m_gravityDir = Vector3.down;
                        ms.component.m_gravityPower = Mathf.Max(ms.originalGravityPower, 0.55f);
                        ms.component.m_stiffnessForce = Mathf.Min(ms.originalStiffness, 0.45f);
                    }
                    else if (ms.isKirihaSide)
                    {
                        ms.component.m_gravityDir = Vector3.down;
                        ms.component.m_gravityPower = Mathf.Max(ms.originalGravityPower, 0.45f);
                        ms.component.m_stiffnessForce = Mathf.Min(ms.originalStiffness, 0.52f);
                    }
                    else // Default Hair_TwinTails: straight-down gravity strong enough to overcome tilted-head T-pose stiffness in Kneel/Lap (no backward stick-out!)
                    {
                        ms.component.m_gravityDir = Vector3.down;
                        ms.component.m_gravityPower = Mathf.Max(ms.originalGravityPower, 0.68f);
                        ms.component.m_stiffnessForce = Mathf.Min(ms.originalStiffness, 0.24f);
                    }
                }
            }
        }

        /// <summary>
        /// Immediately restores prefab-baseline gravity and stiffness on any hair SpringBones currently
        /// overridden by posture-specific gravity rules. Call before SupineSpringBoneFloorGuard.Attach
        /// snapshots SavedSpringParams so non-Supine overrides are never captured as original values.
        /// </summary>
        /// <summary>
        /// Restores every non-breast hair chain bone's localRotation back to its clean prefab rest rotation
        /// captured on initial startup so SupineSpringBoneFloorGuard Attach/Detach never calls Setup(force:true)
        /// on bent/gravity-dragged hair bones!
        /// </summary>
        public void RestoreChainRestRotations()
        {
            if (!_captured) return;
            for (int i = 0; i < _springs.Count; i++)
            {
                ManagedSpring ms = _springs[i];
                if (ms == null || ms.isBreastProxy || ms.chainBones == null || ms.restLocalRots == null) continue;
                int n = Mathf.Min(ms.chainBones.Length, ms.restLocalRots.Length);
                for (int bi = 0; bi < n; bi++)
                {
                    if (ms.chainBones[bi] != null)
                        ms.chainBones[bi].localRotation = ms.restLocalRots[bi];
                }
            }
        }

        public void RestorePostureHairOverrides()
        {
            RestoreLiliaFrillRestRotationsIfNeeded();
            if (!_captured) return;
            for (int i = 0; i < _springs.Count; i++)
            {
                ManagedSpring ms = _springs[i];
                if (ms == null || ms.component == null || !ms.postureOverrideActive) continue;
                ms.component.m_stiffnessForce = ms.originalStiffness;
                ms.component.m_gravityPower = ms.originalGravityPower;
                ms.component.m_gravityDir = ms.originalGravityDir;
                ms.postureOverrideActive = false;
            }
        }

        public void CaptureAndSwitchToManual(bool forceSetup = false)
        {
            if (_captured) return;

            _springs.Clear();
            int hairCount = 0;
            VRMSpringBone[] all = GetComponentsInChildren<VRMSpringBone>(true);
            for (int i = 0; i < all.Length; i++)
            {
                VRMSpringBone sp = all[i];
                if (sp == null) continue;

                var boneList = new List<Transform>(16);
                bool isBreast = false;
                if (sp.RootBones != null)
                {
                    for (int r = 0; r < sp.RootBones.Count; r++)
                    {
                        Transform root = sp.RootBones[r];
                        if (root == null) continue;
                        if (root.name.IndexOf("Breast", System.StringComparison.OrdinalIgnoreCase) >= 0)
                            isBreast = true;
                        CollectChainRecursive(root, boneList);
                    }
                }

                string cmt = sp.m_comment ?? string.Empty;
                bool isKurageBack = !isBreast &&
                    cmt.IndexOf("Kurage_Back", System.StringComparison.OrdinalIgnoreCase) >= 0;
                bool isKurageSideLow = !isBreast &&
                    cmt.IndexOf("Kurage_SideLow", System.StringComparison.OrdinalIgnoreCase) >= 0;
                bool isKiriha25Side = !isBreast &&
                    cmt.IndexOf("Kiriha25_Side", System.StringComparison.OrdinalIgnoreCase) >= 0;
                bool isOdangoSide = !isBreast &&
                    cmt.IndexOf("Odango_Side", System.StringComparison.OrdinalIgnoreCase) >= 0;
                bool isLongAddedHair = !isBreast && !isKurageBack && !isKurageSideLow && !isKiriha25Side && !isOdangoSide &&
                    (cmt.IndexOf("Kiriha", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                     cmt.IndexOf("Odango", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                     cmt.IndexOf("Kurage", System.StringComparison.OrdinalIgnoreCase) >= 0);
                bool isKirihaBackTail = isLongAddedHair &&
                    (cmt.IndexOf("Back", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                     cmt.IndexOf("Tail", System.StringComparison.OrdinalIgnoreCase) >= 0);
                bool isKirihaSide = isLongAddedHair && !isKirihaBackTail &&
                    cmt.IndexOf("Side", System.StringComparison.OrdinalIgnoreCase) >= 0 &&
                    cmt.IndexOf("SideSub", System.StringComparison.OrdinalIgnoreCase) < 0;
                bool isDefaultTwinTails = !isBreast && !isLongAddedHair && !isKurageBack && !isKurageSideLow && !isKiriha25Side && !isOdangoSide &&
                    cmt.IndexOf("Hair_TwinTails", System.StringComparison.OrdinalIgnoreCase) >= 0;
                bool isLiliaShawl = !isBreast && string.Equals(cmt, "LiliaMare_Shawl", System.StringComparison.OrdinalIgnoreCase);
                bool isLiliaRobe = !isBreast && string.Equals(cmt, "LiliaMare_Robe", System.StringComparison.OrdinalIgnoreCase);
                bool isLiliaRibbons = !isBreast && string.Equals(cmt, "LiliaMare_Ribbons", System.StringComparison.OrdinalIgnoreCase);

                // Determine sign-proof outward lateral direction (+1 or -1 along chest.right) for L/R split side springs
                float latSign = 0f;
                if (isKurageSideLow || isKiriha25Side)
                {
                    if (_animator == null) _animator = GetComponentInChildren<Animator>(true);
                    Transform chestRef = _chestT != null
                        ? _chestT
                        : (_animator != null && _animator.isHuman ? _animator.GetBoneTransform(HumanBodyBones.Chest) : null);
                    Transform firstRoot = (sp.RootBones != null && sp.RootBones.Count > 0) ? sp.RootBones[0] : null;
                    if (chestRef != null && firstRoot != null)
                    {
                        float dot = Vector3.Dot(firstRoot.position - chestRef.position, chestRef.right);
                        if (Mathf.Abs(dot) > 0.005f) latSign = dot >= 0f ? 1f : -1f;
                    }
                    if (latSign == 0f)
                    {
                        if (cmt.EndsWith("_L", System.StringComparison.OrdinalIgnoreCase)) latSign = -1f;
                        else if (cmt.EndsWith("_R", System.StringComparison.OrdinalIgnoreCase)) latSign = 1f;
                    }
                }

                var restRots = new Quaternion[boneList.Count];
                for (int bi = 0; bi < boneList.Count; bi++)
                    restRots[bi] = boneList[bi] != null ? boneList[bi].localRotation : Quaternion.identity;

                var ms = new ManagedSpring
                {
                    component = sp,
                    originalType = sp.m_updateType,
                    originalDrag = sp.m_dragForce,
                    originalStiffness = sp.m_stiffnessForce,
                    originalGravityPower = sp.m_gravityPower,
                    originalGravityDir = sp.m_gravityDir,
                    isBreastProxy = isBreast,
                    isKirihaBackOrTail = isKirihaBackTail,
                    isKurageBack = isKurageBack,
                    isKurageSideLow = isKurageSideLow,
                    isKiriha25Side = isKiriha25Side,
                    isKirihaSide = isKirihaSide,
                    isDefaultTwinTails = isDefaultTwinTails,
                    isLiliaShawl = isLiliaShawl,
                    isLiliaRobe = isLiliaRobe,
                    isLiliaRibbons = isLiliaRibbons,
                    lateralSideSign = latSign,
                    chainBones = boneList.ToArray(),
                    restLocalRots = restRots,
                    prevLocalRots = new Quaternion[boneList.Count],
                    currLocalRots = new Quaternion[boneList.Count],
                    hasSnapshots = false
                };

                sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                if (forceSetup) sp.Setup();

                if (!isBreast) hairCount += boneList.Count;
                _springs.Add(ms);
            }

            CacheLiliaMareFrillBones();

            ManagedHairBoneCount = hairCount;
            _accumulatorSec = 0f;
            _stationaryElapsedSec = 0f;
            StationaryBlend01 = 0f;
            _hasPrevKinematics = false;
            _captured = true;
        }

        public void RestoreOriginalSettings()
        {
            RestoreLiliaFrillRestRotationsIfNeeded();
            if (!_captured) return;
            for (int i = 0; i < _springs.Count; i++)
            {
                ManagedSpring ms = _springs[i];
                if (ms.component == null) continue;
                ms.component.m_updateType = ms.originalType;
                ms.component.m_dragForce = ms.originalDrag;
                if (ms.postureOverrideActive && !SupineSpringBoneFloorGuard.IsActive)
                {
                    ms.component.m_stiffnessForce = ms.originalStiffness;
                    ms.component.m_gravityPower = ms.originalGravityPower;
                    ms.component.m_gravityDir = ms.originalGravityDir;
                    ms.postureOverrideActive = false;
                }
            }
            _springs.Clear();
            _captured = false;
            StationaryBlend01 = 0f;
        }

        /// <summary>
        /// Resets Verlet rotation snapshots on active non-breast hair VRMSpringBones whenever the player
        /// switches hairstyles or body variants at runtime, preventing stale posture snapshots from whipping.
        /// </summary>
        public void ResetHairSpringSnapshots()
        {
            if (!_captured)
                CaptureAndSwitchToManual(forceSetup: true);

            RestoreChainRestRotations();

            for (int i = 0; i < _springs.Count; i++)
            {
                ManagedSpring ms = _springs[i];
                if (ms == null || ms.isBreastProxy || ms.component == null) continue;
                ms.hasSnapshots = false;
                ms.initDampSteps = 0;
                if (!SupineSpringBoneFloorGuard.IsActive)
                    ms.component.m_dragForce = ms.originalDrag;
                if (ms.component.isActiveAndEnabled)
                {
                    // Setup(force: false) preserves the clean prefab m_initialLocalRotationMap while initializing any
                    // newly activated hairstyle; ReinitializeRotation() resets world-space Verlet tails to the live Head!
                    ms.component.Setup(force: false);
                    ms.component.ExternalForce = Vector3.zero;
                    ms.component.ReinitializeRotation();
                }
            }

            _stationaryElapsedSec = 0f;
            StationaryBlend01 = 0f;
            _hasPrevKinematics = false;
        }

        /// <summary>
        /// Re-synchronizes managed VRMSpringBone components and cached chain bone arrays after
        /// runtime spring splitting/restoration (e.g. SupineSpringBoneFloorGuard Attach/Detach),
        /// preserving original baseline parameters for pre-existing components.
        /// </summary>
        public void RefreshSpringChains(bool forceSetup = true)
        {
            if (!_captured)
                return;

            var prevByComp = new Dictionary<VRMSpringBone, ManagedSpring>(_springs.Count);
            var restRotByBone = new Dictionary<Transform, Quaternion>(128);
            for (int i = 0; i < _springs.Count; i++)
            {
                ManagedSpring ms = _springs[i];
                if (ms != null && ms.component != null)
                    prevByComp[ms.component] = ms;
                if (ms != null && ms.chainBones != null && ms.restLocalRots != null)
                {
                    int rn = Mathf.Min(ms.chainBones.Length, ms.restLocalRots.Length);
                    for (int bi = 0; bi < rn; bi++)
                    {
                        if (ms.chainBones[bi] != null && !restRotByBone.ContainsKey(ms.chainBones[bi]))
                            restRotByBone[ms.chainBones[bi]] = ms.restLocalRots[bi];
                    }
                }
            }

            _springs.Clear();
            int hairCount = 0;
            VRMSpringBone[] all = GetComponentsInChildren<VRMSpringBone>(true);
            for (int i = 0; i < all.Length; i++)
            {
                VRMSpringBone sp = all[i];
                if (sp == null) continue;

                var boneList = new List<Transform>(16);
                bool isBreast = false;
                if (sp.RootBones != null)
                {
                    for (int r = 0; r < sp.RootBones.Count; r++)
                    {
                        Transform root = sp.RootBones[r];
                        if (root == null) continue;
                        if (root.name.IndexOf("Breast", System.StringComparison.OrdinalIgnoreCase) >= 0)
                            isBreast = true;
                        CollectChainRecursive(root, boneList);
                    }
                }

                string cmt = sp.m_comment ?? string.Empty;
                bool isLongAddedHair = !isBreast &&
                    (cmt.IndexOf("Kiriha", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                     cmt.IndexOf("Odango", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                     cmt.IndexOf("Kurage", System.StringComparison.OrdinalIgnoreCase) >= 0);
                bool isKirihaBackTail = isLongAddedHair &&
                    (cmt.IndexOf("Back", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                     cmt.IndexOf("Tail", System.StringComparison.OrdinalIgnoreCase) >= 0);
                bool isKirihaSide = isLongAddedHair && !isKirihaBackTail &&
                    cmt.IndexOf("Side", System.StringComparison.OrdinalIgnoreCase) >= 0 &&
                    cmt.IndexOf("SideSub", System.StringComparison.OrdinalIgnoreCase) < 0;
                bool isDefaultTwinTails = !isBreast && !isLongAddedHair &&
                    cmt.IndexOf("Hair_TwinTails", System.StringComparison.OrdinalIgnoreCase) >= 0;
                bool isLiliaShawl = !isBreast && string.Equals(cmt, "LiliaMare_Shawl", System.StringComparison.OrdinalIgnoreCase);
                bool isLiliaRobe = !isBreast && string.Equals(cmt, "LiliaMare_Robe", System.StringComparison.OrdinalIgnoreCase);
                bool isLiliaRibbons = !isBreast && string.Equals(cmt, "LiliaMare_Ribbons", System.StringComparison.OrdinalIgnoreCase);

                var newRestRots = new Quaternion[boneList.Count];
                for (int bi = 0; bi < boneList.Count; bi++)
                {
                    Transform bt = boneList[bi];
                    if (bt != null && restRotByBone.TryGetValue(bt, out Quaternion rr))
                        newRestRots[bi] = rr;
                    else
                        newRestRots[bi] = bt != null ? bt.localRotation : Quaternion.identity;
                }

                ManagedSpring ms;
                if (prevByComp.TryGetValue(sp, out ManagedSpring existing))
                {
                    ms = existing;
                    ms.chainBones = boneList.ToArray();
                    ms.restLocalRots = newRestRots;
                    ms.prevLocalRots = new Quaternion[boneList.Count];
                    ms.currLocalRots = new Quaternion[boneList.Count];
                    ms.hasSnapshots = false;
                }
                else
                {
                    ms = new ManagedSpring
                    {
                        component = sp,
                        originalType = sp.m_updateType,
                        originalDrag = sp.m_dragForce,
                        originalStiffness = sp.m_stiffnessForce,
                        originalGravityPower = sp.m_gravityPower,
                        originalGravityDir = sp.m_gravityDir,
                        isBreastProxy = isBreast,
                        isKirihaBackOrTail = isKirihaBackTail,
                        isKirihaSide = isKirihaSide,
                        isDefaultTwinTails = isDefaultTwinTails,
                        isLiliaShawl = isLiliaShawl,
                        isLiliaRobe = isLiliaRobe,
                        isLiliaRibbons = isLiliaRibbons,
                        chainBones = boneList.ToArray(),
                        restLocalRots = newRestRots,
                        prevLocalRots = new Quaternion[boneList.Count],
                        currLocalRots = new Quaternion[boneList.Count],
                        hasSnapshots = false
                    };
                }

                sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                if (forceSetup && sp.isActiveAndEnabled)
                    sp.Setup(force: true);

                if (!isBreast) hairCount += boneList.Count;
                _springs.Add(ms);
            }

            CacheLiliaMareFrillBones();

            ManagedHairBoneCount = hairCount;
            _stationaryElapsedSec = 0f;
            StationaryBlend01 = 0f;
            _hasPrevKinematics = false;
        }

        private void CacheLiliaMareFrillBones()
        {
            _liliaRobeFrillRootL = null;
            _liliaRobeFrillRootR = null;
            _liliaRibbonRootL = null;
            _liliaRibbonRootR = null;
            var frills = new List<Transform>(12);
            var restPos = new List<Vector3>(12);
            var restRots = new List<Quaternion>(12);
            var samplePts = new List<Vector3>(12);
            var sampleRads = new List<float>(12);

            SkinnedMeshRenderer robeSmr = null;
            Transform[] allTrs = GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < allTrs.Length; i++)
            {
                Transform t = allTrs[i];
                if (t == null) continue;
                if (string.Equals(t.name, "E#3_Robe_Frill_Root_L", System.StringComparison.Ordinal))
                    _liliaRobeFrillRootL = t;
                else if (string.Equals(t.name, "E#3_Robe_Frill_Root_R", System.StringComparison.Ordinal))
                    _liliaRobeFrillRootR = t;
                else if (string.Equals(t.name, "E#3_Robe_Ribbon_Root_L", System.StringComparison.Ordinal))
                {
                    _liliaRibbonRootL = t;
                    _liliaRibbonRestPosL = t.localPosition;
                }
                else if (string.Equals(t.name, "E#3_Robe_Ribbon_Root_R", System.StringComparison.Ordinal))
                {
                    _liliaRibbonRootR = t;
                    _liliaRibbonRestPosR = t.localPosition;
                }
                else if (string.Equals(t.name, "LiliaMare_Robe", System.StringComparison.Ordinal))
                    robeSmr = t.GetComponent<SkinnedMeshRenderer>();
            }

            // Precompute exact mesh-vertex local centroids & extents per frill bone directly from LiliaMare_Robe.sharedMesh
            var boneCentroidLocal = new Dictionary<Transform, Vector3>(12);
            var boneMaxRadius = new Dictionary<Transform, float>(12);
            if (robeSmr != null && robeSmr.sharedMesh != null && robeSmr.sharedMesh.isReadable)
            {
                Mesh mesh = robeSmr.sharedMesh;
                Transform[] bones = robeSmr.bones;
                Matrix4x4[] bindposes = mesh.bindposes;
                Vector3[] verts = mesh.vertices;
                BoneWeight[] bws = mesh.boneWeights;
                if (bones != null && bindposes != null && verts != null && bws != null && bws.Length == verts.Length)
                {
                    var frillBoneIdx = new Dictionary<int, Transform>(12);
                    for (int bi = 0; bi < bones.Length && bi < bindposes.Length; bi++)
                    {
                        Transform bt = bones[bi];
                        if (bt != null && bt.name.StartsWith("E#3_Robe_Frill_Root_", System.StringComparison.Ordinal) &&
                            bt != _liliaRobeFrillRootL && bt != _liliaRobeFrillRootR)
                        {
                            frillBoneIdx[bi] = bt;
                        }
                    }
                    var sumPos = new Dictionary<Transform, Vector3>(12);
                    var cntPos = new Dictionary<Transform, int>(12);
                    var maxR = new Dictionary<Transform, float>(12);
                    for (int vi = 0; vi < verts.Length; vi++)
                    {
                        int bi = bws[vi].boneIndex0;
                        if (bws[vi].weight0 < 0.35f || !frillBoneIdx.TryGetValue(bi, out Transform bt)) continue;
                        Vector3 localV = bindposes[bi].MultiplyPoint3x4(verts[vi]);
                        sumPos[bt] = sumPos.TryGetValue(bt, out Vector3 acc) ? (acc + localV) : localV;
                        cntPos[bt] = cntPos.TryGetValue(bt, out int cnt) ? (cnt + 1) : 1;
                    }
                    foreach (var kv in sumPos)
                    {
                        int cnt = cntPos[kv.Key];
                        if (cnt > 0) boneCentroidLocal[kv.Key] = kv.Value / cnt;
                    }
                    for (int vi = 0; vi < verts.Length; vi++)
                    {
                        int bi = bws[vi].boneIndex0;
                        if (bws[vi].weight0 < 0.35f || !frillBoneIdx.TryGetValue(bi, out Transform bt)) continue;
                        if (!boneCentroidLocal.TryGetValue(bt, out Vector3 cen)) continue;
                        Vector3 localV = bindposes[bi].MultiplyPoint3x4(verts[vi]);
                        float d = (localV - cen).magnitude;
                        if (!maxR.TryGetValue(bt, out float curR) || d > curR) maxR[bt] = d;
                    }
                    foreach (var kv in maxR) boneMaxRadius[kv.Key] = kv.Value;
                }
            }

            void CollectFrillChildren(Transform root)
            {
                if (root == null) return;
                for (int c = 0; c < root.childCount; c++)
                {
                    Transform ch = root.GetChild(c);
                    if (ch == null) continue;
                    frills.Add(ch);
                    restPos.Add(ch.localPosition);
                    restRots.Add(ch.localRotation);
                    if (boneCentroidLocal.TryGetValue(ch, out Vector3 cen))
                    {
                        samplePts.Add(cen);
                        sampleRads.Add(boneMaxRadius.TryGetValue(ch, out float r) ? Mathf.Clamp(r * 0.68f, 0.018f, 0.055f) : 0.032f);
                    }
                    else
                    {
                        samplePts.Add(new Vector3(0f, -0.05f, 0f));
                        sampleRads.Add(0.032f);
                    }
                }
            }
            CollectFrillChildren(_liliaRobeFrillRootL);
            CollectFrillChildren(_liliaRobeFrillRootR);

            _liliaFrillBones = frills.ToArray();
            _liliaFrillRestLocalPos = restPos.ToArray();
            _liliaFrillRestLocalRots = restRots.ToArray();
            _liliaFrillLocalSamplePts = samplePts.ToArray();
            _liliaFrillSampleRadii = sampleRads.ToArray();
            _liliaFrillOverrideActive = false;
        }

        private void RestoreLiliaFrillRestRotationsIfNeeded()
        {
            if (!_liliaFrillOverrideActive) return;
            for (int i = 0; i < _liliaFrillBones.Length; i++)
            {
                if (_liliaFrillBones[i] != null)
                {
                    if (i < _liliaFrillRestLocalPos.Length) _liliaFrillBones[i].localPosition = _liliaFrillRestLocalPos[i];
                    if (i < _liliaFrillRestLocalRots.Length) _liliaFrillBones[i].localRotation = _liliaFrillRestLocalRots[i];
                }
            }
            if (_liliaRibbonRootL != null) _liliaRibbonRootL.localPosition = _liliaRibbonRestPosL;
            if (_liliaRibbonRootR != null) _liliaRibbonRootR.localPosition = _liliaRibbonRestPosR;
            _liliaFrillOverrideActive = false;
        }

        /// <summary>
        /// Strictly scoped Scene_Lap (SeizaSupinePartnerController active) deterministic cloth-surface & bed-floor
        /// projection for Lilia Mare's cape (LiliaMare_Shawl), back robe (LiliaMare_Robe), sleeve ribbons
        /// (LiliaMare_Ribbons), and rigid sleeve frills (E#3_Robe_Frill_Root_L/R).
        /// Invoked strictly POST-IK (from SoftBodyBreastController right after SelfHandBreastRigController
        /// finalizes UpperArm/LowerArm poses, or from StepHairPostBlend during transition blends).
        /// Preserves exact bone lengths (zero mesh stretch) and has 0% execution outside Scene_Lap or other outfits.
        /// </summary>
        public void ApplyPostIkLapClothGuards()
        {
            if (!_captured) return;
            if (_seizaCtrl == null)
                _seizaCtrl = GetComponentInChildren<SeizaSupinePartnerController>(true);

            bool hasActiveLiliaSpring = false;
            for (int i = 0; i < _springs.Count; i++)
            {
                ManagedSpring ms = _springs[i];
                if (ms != null && (ms.isLiliaShawl || ms.isLiliaRobe || ms.isLiliaRibbons) &&
                    ms.component != null && ms.component.isActiveAndEnabled)
                {
                    hasActiveLiliaSpring = true;
                    break;
                }
            }

            if (!hasActiveLiliaSpring || _seizaCtrl == null ||
                !_seizaCtrl.TryGetLapPartnerCapsules(out LapPartnerCapsule[] partnerCaps, out int partnerCapCount,
                    out float bedFloorY, out Vector3 baseOriginW, out Quaternion baseRotW))
            {
                RestoreLiliaFrillRestRotationsIfNeeded();
                return;
            }

            if (_animator == null) _animator = GetComponentInChildren<Animator>(true);
            if (_animator != null && _animator.isHuman)
            {
                if (_lLowerLegT == null) _lLowerLegT = _animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                if (_rLowerLegT == null) _rLowerLegT = _animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                if (_lFootT == null) _lFootT = _animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                if (_rFootT == null) _rFootT = _animator.GetBoneTransform(HumanBodyBones.RightFoot);
                if (_lToesT == null) _lToesT = _animator.GetBoneTransform(HumanBodyBones.LeftToes);
                if (_rToesT == null) _rToesT = _animator.GetBoneTransform(HumanBodyBones.RightToes);
            }

            Vector3 upW = baseRotW * Vector3.up;
            Vector3 backW = -(baseRotW * Vector3.forward);
            Vector3 rightW = baseRotW * Vector3.right;

            // Gently lift sleeve ribbon roots if the lowered forearm presses their proximal anchor into the partner's thigh
            void LiftRootAbovePartner(Transform rootT, Vector3 restLocalPos, float clearMargin)
            {
                if (rootT == null) return;
                rootT.localPosition = restLocalPos;
                Vector3 wp = rootT.position;
                float sideSign = Vector3.Dot(wp - baseOriginW, rightW) >= 0f ? 1f : -1f;
                Vector3 outW = rightW * sideSign;
                Vector3 cur = wp;
                bool lifted = false;
                for (int ci = 0; ci < partnerCapCount; ci++)
                {
                    if (PushOutOfTaperedCapsule(ref cur, partnerCaps[ci].a, partnerCaps[ci].b,
                        partnerCaps[ci].radiusA + clearMargin, partnerCaps[ci].radiusB + clearMargin,
                        upW, backW, outW, preferOverTop: true))
                        lifted = true;
                }
                if (lifted)
                {
                    Vector3 delta = cur - wp;
                    float mag = delta.magnitude;
                    if (mag > 0.055f) delta *= 0.055f / mag;
                    rootT.position = wp + delta;
                }
            }
            LiftRootAbovePartner(_liliaRibbonRootL, _liliaRibbonRestPosL, 0.022f);
            LiftRootAbovePartner(_liliaRibbonRootR, _liliaRibbonRestPosR, 0.022f);

            // Project each Lilia Mare spring chain (Shawl, Robe, Ribbons) parent -> child cleanly over partner + Milltina feet + bed
            for (int i = 0; i < _springs.Count; i++)
            {
                ManagedSpring ms = _springs[i];
                if (ms == null || ms.component == null || !ms.component.isActiveAndEnabled) continue;
                if (!ms.isLiliaShawl && !ms.isLiliaRobe && !ms.isLiliaRibbons) continue;

                float partnerMargin = ms.isLiliaShawl ? 0.052f : (ms.isLiliaRobe ? 0.038f : 0.046f);
                float millFootMargin = ms.isLiliaShawl ? 0.042f : 0.030f;
                float floorMargin = ms.isLiliaShawl ? 0.054f : (ms.isLiliaRobe ? 0.058f : 0.034f);

                var roots = ms.component.RootBones;
                if (roots == null) continue;
                for (int r = 0; r < roots.Count; r++)
                {
                    Transform root = roots[r];
                    if (root == null) continue;
                    // Side sign for gentle outward-over-thigh escape if directly centered on a thigh
                    float sideSign = Vector3.Dot(root.position - baseOriginW, rightW) >= 0f ? 1f : -1f;
                    ProjectClothChainRecursive(
                        root,
                        partnerCaps, partnerCapCount,
                        bedFloorY, floorMargin,
                        partnerMargin, millFootMargin,
                        upW, backW, rightW * sideSign);
                }
            }

            // Compress/fold ONLY penetrating bell-sleeve frill petals (E#3_Robe_Frill_Root_L/R) smoothly up onto the
            // partner's thigh surface using each petal's exact mesh-vertex local centroid & extent (upper petals stay 0% moved!).
            if (_liliaFrillBones.Length > 0)
            {
                for (int fi = 0; fi < _liliaFrillBones.Length; fi++)
                {
                    Transform fb = _liliaFrillBones[fi];
                    if (fb == null) continue;
                    fb.localPosition = _liliaFrillRestLocalPos[fi];
                    fb.localRotation = _liliaFrillRestLocalRots[fi];

                    Vector3 cenLocal = _liliaFrillLocalSamplePts[fi];
                    float rad = _liliaFrillSampleRadii[fi];
                    Vector3 cenW = fb.TransformPoint(cenLocal);
                    float sideSign = Vector3.Dot(cenW - baseOriginW, rightW) >= 0f ? 1f : -1f;
                    Vector3 outW = rightW * sideSign;

                    Vector3 cur = cenW;
                    bool hit = false;
                    for (int iter = 0; iter < 3; iter++)
                    {
                        bool iterHit = false;
                        for (int ci = 0; ci < partnerCapCount; ci++)
                        {
                            if (PushOutOfTaperedCapsule(ref cur, partnerCaps[ci].a, partnerCaps[ci].b,
                                partnerCaps[ci].radiusA + rad, partnerCaps[ci].radiusB + rad,
                                upW, backW, outW, preferOverTop: true))
                                iterHit = true;
                        }
                        float minY = bedFloorY + rad;
                        if (cur.y < minY) { cur.y = minY; iterHit = true; }
                        if (!iterHit) break;
                        hit = true;
                    }

                    if (hit)
                    {
                        Vector3 pivotW = fb.position;
                        Vector3 origRel = cenW - pivotW;
                        float origLen = origRel.magnitude;
                        if (origLen > 0.008f)
                        {
                            // Fold the petal rotation smoothly upward/outward (capped at 55 deg so lace drapes naturally!)
                            Vector3 wantRel = cur - pivotW;
                            if (wantRel.sqrMagnitude > 1e-8f)
                            {
                                Quaternion fullRot = Quaternion.FromToRotation(origRel / origLen, wantRel.normalized);
                                fullRot.ToAngleAxis(out float ang, out Vector3 ax);
                                if (ang > 180f) ang -= 360f;
                                if (Mathf.Abs(ang) > 0.25f && ax.sqrMagnitude > 1e-6f)
                                {
                                    float clampedAng = Mathf.Clamp(ang, -55f, 55f);
                                    fb.rotation = Quaternion.AngleAxis(clampedAng, ax) * fb.rotation;
                                }
                            }
                        }

                        // Re-sample post-rotation centroid and gently tuck the petal upward against the thigh if still touching
                        Vector3 postCenW = fb.TransformPoint(cenLocal);
                        Vector3 postCur = postCenW;
                        bool stillHit = false;
                        for (int ci = 0; ci < partnerCapCount; ci++)
                        {
                            if (PushOutOfTaperedCapsule(ref postCur, partnerCaps[ci].a, partnerCaps[ci].b,
                                partnerCaps[ci].radiusA + rad, partnerCaps[ci].radiusB + rad,
                                upW, backW, outW, preferOverTop: true))
                                stillHit = true;
                        }
                        if (stillHit)
                        {
                            Vector3 shift = postCur - postCenW;
                            float sm = shift.magnitude;
                            if (sm > 0.075f) shift *= 0.075f / sm;
                            fb.position += shift;
                        }
                    }
                }
                _liliaFrillOverrideActive = true;
            }
        }

        private void ProjectClothChainRecursive(
            Transform bone,
            LapPartnerCapsule[] partnerCaps,
            int partnerCapCount,
            float bedFloorY,
            float floorMargin,
            float partnerMargin,
            float millFootMargin,
            Vector3 upW,
            Vector3 backW,
            Vector3 outSideW)
        {
            if (bone == null) return;

            if (bone.childCount > 0)
            {
                Transform child = bone.GetChild(0);
                if (child != null)
                {
                    Vector3 seg = child.position - bone.position;
                    float segLen = seg.magnitude;
                    if (segLen > 1e-4f)
                    {
                        Vector3 targetPos = ResolveClothPoint(
                            child.position, bone.position, segLen,
                            partnerCaps, partnerCapCount,
                            bedFloorY, floorMargin,
                            partnerMargin, millFootMargin,
                            upW, backW, outSideW,
                            out bool moved);
                        if (moved)
                        {
                            Vector3 newSeg = targetPos - bone.position;
                            if (newSeg.sqrMagnitude > 1e-8f)
                                bone.rotation = Quaternion.FromToRotation(seg / segLen, newSeg.normalized) * bone.rotation;
                        }
                    }
                }
                for (int c = 0; c < bone.childCount; c++)
                {
                    ProjectClothChainRecursive(
                        bone.GetChild(c),
                        partnerCaps, partnerCapCount,
                        bedFloorY, floorMargin,
                        partnerMargin, millFootMargin,
                        upW, backW, outSideW);
                }
            }
            else if (bone.parent != null)
            {
                // Leaf bone: project virtual 55mm fabric tail tip cleanly above partner/bed
                Vector3 seg = bone.position - bone.parent.position;
                float parentLen = seg.magnitude;
                if (parentLen > 1e-4f)
                {
                    const float leafTailLen = 0.055f;
                    Vector3 tipDir = seg / parentLen;
                    Vector3 tipW = bone.position + tipDir * leafTailLen;
                    Vector3 targetPos = ResolveClothPoint(
                        tipW, bone.position, leafTailLen,
                        partnerCaps, partnerCapCount,
                        bedFloorY, floorMargin,
                        partnerMargin, millFootMargin,
                        upW, backW, outSideW,
                        out bool moved);
                    if (moved)
                    {
                        Vector3 newSeg = targetPos - bone.position;
                        if (newSeg.sqrMagnitude > 1e-8f)
                            bone.rotation = Quaternion.FromToRotation(tipDir, newSeg.normalized) * bone.rotation;
                    }
                }
            }
        }

        private Vector3 ResolveClothPoint(
            Vector3 p,
            Vector3 pivot,
            float segLen,
            LapPartnerCapsule[] partnerCaps,
            int partnerCapCount,
            float bedFloorY,
            float floorMargin,
            float partnerMargin,
            float millFootMargin,
            Vector3 upW,
            Vector3 backW,
            Vector3 outSideW,
            out bool moved)
        {
            moved = false;
            Vector3 cur = p;

            // 4 lightweight relaxation passes resolve simultaneous partner-thigh + bed-floor intersections cleanly
            for (int iter = 0; iter < 4; iter++)
            {
                bool iterMoved = false;

                // 1) Push cleanly OVER / OUTSIDE supine partner body & thigh capsules
                for (int ci = 0; ci < partnerCapCount; ci++)
                {
                    if (PushOutOfTaperedCapsule(ref cur, partnerCaps[ci].a, partnerCaps[ci].b,
                        partnerCaps[ci].radiusA + partnerMargin, partnerCaps[ci].radiusB + partnerMargin,
                        upW, backW, outSideW, preferOverTop: true))
                    {
                        iterMoved = true;
                    }
                }

                // 2) Push cleanly OVER Milltina's own W-sit lower legs & feet (eliminates Shawl vs Toe_L/R clipping)
                if (_lLowerLegT != null && _lFootT != null)
                {
                    if (PushOutOfTaperedCapsule(ref cur, _lLowerLegT.position, _lFootT.position,
                        0.056f + millFootMargin, 0.044f + millFootMargin, upW, backW, outSideW, preferOverTop: true))
                        iterMoved = true;
                }
                if (_lFootT != null && _lToesT != null)
                {
                    if (PushOutOfTaperedCapsule(ref cur, _lFootT.position, _lToesT.position,
                        0.044f + millFootMargin, 0.036f + millFootMargin, upW, backW, outSideW, preferOverTop: true))
                        iterMoved = true;
                }
                if (_rLowerLegT != null && _rFootT != null)
                {
                    if (PushOutOfTaperedCapsule(ref cur, _rLowerLegT.position, _rFootT.position,
                        0.056f + millFootMargin, 0.044f + millFootMargin, upW, backW, outSideW, preferOverTop: true))
                        iterMoved = true;
                }
                if (_rFootT != null && _rToesT != null)
                {
                    if (PushOutOfTaperedCapsule(ref cur, _rFootT.position, _rToesT.position,
                        0.044f + millFootMargin, 0.036f + millFootMargin, upW, backW, outSideW, preferOverTop: true))
                        iterMoved = true;
                }

                // 3) Clamp strictly above bed surface (Y >= bedFloorY + floorMargin), sliding horizontally along back/out
                //    while preserving exact bone segment length so cloth rests smoothly atop the mattress!
                float minY = bedFloorY + floorMargin;
                if (cur.y < minY)
                {
                    cur.y = minY;
                    Vector3 rel = cur - pivot;
                    float dy = cur.y - pivot.y;
                    float remSq = segLen * segLen - dy * dy;
                    if (remSq > 1e-6f)
                    {
                        Vector3 horiz = new Vector3(rel.x, 0f, rel.z);
                        if (horiz.sqrMagnitude < 1e-6f)
                            horiz = new Vector3(backW.x * 0.7f + outSideW.x * 0.7f, 0f, backW.z * 0.7f + outSideW.z * 0.7f);
                        float hLen = horiz.magnitude;
                        if (hLen > 1e-6f)
                        {
                            float targetH = Mathf.Sqrt(remSq);
                            Vector3 hDir = horiz / hLen;
                            cur = new Vector3(pivot.x + hDir.x * targetH, minY, pivot.z + hDir.z * targetH);
                        }
                    }
                    iterMoved = true;
                }

                if (iterMoved)
                {
                    moved = true;
                    Vector3 d = cur - pivot;
                    float dLen = d.magnitude;
                    if (dLen > 1e-6f)
                        cur = pivot + d * (segLen / dLen);
                }
                else
                {
                    break;
                }
            }
            return cur;
        }

        private static bool PushOutOfTaperedCapsule(
            ref Vector3 p,
            Vector3 a,
            Vector3 b,
            float rA,
            float rB,
            Vector3 upW,
            Vector3 backW,
            Vector3 outSideW,
            bool preferOverTop)
        {
            Vector3 ab = b - a;
            float abSq = ab.sqrMagnitude;
            float t = abSq > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / abSq) : 0f;
            Vector3 q = a + ab * t;
            float rad = Mathf.Lerp(rA, rB, t);
            Vector3 diff = p - q;
            float distSq = diff.sqrMagnitude;
            if (distSq >= rad * rad)
                return false;

            float dist = Mathf.Sqrt(distSq);
            Vector3 nrm;
            if (dist > 1e-5f)
            {
                nrm = diff / dist;
            }
            else
            {
                nrm = (upW * 0.75f + backW * 0.45f + outSideW * 0.45f).normalized;
            }

            if (preferOverTop)
            {
                // Never push hanging cloth DOWNWARD into the mattress beneath a supine partner thigh;
                // steer smoothly over the top / back-outer curve of the thigh so fabric drapes naturally above!
                float upDot = Vector3.Dot(nrm, upW);
                if (upDot < 0.45f)
                {
                    nrm = (nrm + upW * (0.65f - upDot) + backW * 0.25f + outSideW * 0.15f).normalized;
                }
            }

            p = q + nrm * (rad + 0.001f);
            return true;
        }

        private static void CollectChainRecursive(Transform t, List<Transform> dest)
        {
            if (t == null) return;
            dest.Add(t);
            for (int i = 0; i < t.childCount; i++)
                CollectChainRecursive(t.GetChild(i), dest);
        }
    }
}
