using System;
using System.Collections.Generic;
using UnityEngine;
using VRGame.UI;

namespace VRProject.MfpBridge
{
    /// <summary>
    /// Bidirectional Animator <-> MultiFunPlayer integration controller with smooth fallback.
    ///
    /// Outbound (Unity -> MFP):
    ///   Watches targetAnimator state changes, looks up the matching EncryptedFunscriptPack,
    ///   pushes the decrypted waveform pack in memory via MfpOfsWebSocketServer, streams loop-normalized
    ///   playback time &amp; speed, and calls ForceSync() immediately on state switches or loop rewinds.
    ///   Safely skips sending (zero exceptions / zero log spam) whenever stateMappings is empty or a state's pack is null.
    ///
    /// Inbound (MFP -> Unity):
    ///   Reads limiter-clamped 6-axis values (0.0f..1.0f) from MfpTCodeUdpReceiver and smoothly blends
    ///   (0.2s default) Transform local offsets and/or Animator float parameters in LateUpdate,
    ///   automatically falling back to standard Unity animation whenever UDP reception stops.
    /// </summary>
    [DefaultExecutionOrder(12500)]
    public class MfpAnimationBridge : MonoBehaviour
    {
        [Serializable]
        public sealed class StateFunscriptMapping
        {
            [Tooltip("Animator state short name (e.g. 'PZ1_Lap_002') or full path (e.g. 'Base Layer.PZ1_Lap_002').")]
            public string stateName = string.Empty;

            [Tooltip("Encrypted multi-axis Funscript pack for this state. Safe to leave null until waveforms are authored.")]
            public EncryptedFunscriptPack funscriptPack;

            [Tooltip("Optional clip duration override (seconds). Leave <= 0 to use Animator clip length or pack duration.")]
            [Min(0f)] public float durationOverrideSec = 0f;

            [NonSerialized] private bool _hashCached;
            [NonSerialized] private int _cachedHash;

            public int StateHash
            {
                get
                {
                    if (!_hashCached)
                    {
                        _cachedHash = string.IsNullOrWhiteSpace(stateName) ? 0 : Animator.StringToHash(stateName.Trim());
                        _hashCached = true;
                    }
                    return _cachedHash;
                }
            }

            public void InvalidateHashCache()
            {
                _hashCached = false;
            }
        }

        [Header("Core Links")]
        [SerializeField] private Animator targetAnimator;
        [SerializeField] private int animatorLayerIndex = 0;
        [SerializeField] private MfpOfsWebSocketServer webSocketServer;
        [SerializeField] private MfpTCodeUdpReceiver udpReceiver;
        [SerializeField] private SettingsMenuController settingsMenuController;

        [Header("Outbound: Animator State -> EncryptedFunscriptPack")]
        [SerializeField] private List<StateFunscriptMapping> stateMappings = new List<StateFunscriptMapping>();
        [Tooltip("Number of seamless in-memory loop repetitions streamed to MultiFunPlayer so looping motions stay monotonic and never trigger MFP's 4-second SyncOnSeek brake.")]
        [Range(1, 1200)] [SerializeField] private int virtualLoopRepeats = 600;
        [Tooltip("Lead-in loop offset inside the tiled timeline so negative delay offsets (e.g. -200ms) at t=0 never clamp at 0.0s.")]
        [Range(0, 10)] [SerializeField] private int monotonicLeadInLoops = 2;
        [Tooltip("Gates outbound motion playback to MultiFunPlayer (controlled by Tab 3 動作開始). When false, MFP stays paused while connection remains open.")]
        [SerializeField] private bool motionOutputEnabled = true;
        [Tooltip("Real-time delay offset in milliseconds (-200..+200 ms). -1ms sends motion 1ms earlier (past); +1ms sends motion 1ms later (future).")]
        [Range(-200, 200)] [SerializeField] private int delayOffsetMs = 0;
        [Tooltip("Duration (seconds) to gently glide all 6 stroker axes from their current pose to the incoming motion's matching cycle phase during motion switches.")]
        [Range(0.25f, 5.00f)] [SerializeField] private float motionTransitionRampSec = 1.0f;

        [Header("Inbound: Transform Offset Target (Optional)")]
        [Tooltip("Target Transform driven by MFP 6-axis values when UDP reception is active.")]
        [SerializeField] private Transform targetTransform;
        [Tooltip("True when targetTransform is driven by Animator each frame (applies additive offset in LateUpdate). False caches initial rest pose to prevent drift on static Transforms.")]
        [SerializeField] private bool additiveOverAnimatedPose = true;

        [Tooltip("Linear offset amplitudes (meters) from neutral 0.5f: L0=Stroke(Y), L1=Surge(Z), L2=Sway(X).")]
        [SerializeField] private float strokeAmplitudeMeters = 0.05f;
        [SerializeField] private float surgeAmplitudeMeters = 0.03f;
        [SerializeField] private float swayAmplitudeMeters = 0.03f;

        [Tooltip("Rotational offset amplitudes (degrees) from neutral 0.5f: R0=Twist(Y), R1=Roll(Z), R2=Pitch(X).")]
        [SerializeField] private float twistAmplitudeDeg = 12f;
        [SerializeField] private float rollAmplitudeDeg = 10f;
        [SerializeField] private float pitchAmplitudeDeg = 12f;

        [Header("Inbound: Optional Animator Parameters")]
        [SerializeField] private bool writeAnimatorParameters = false;
        [SerializeField] private string paramL0 = "Mfp_L0";
        [SerializeField] private string paramL1 = "Mfp_L1";
        [SerializeField] private string paramL2 = "Mfp_L2";
        [SerializeField] private string paramR0 = "Mfp_R0";
        [SerializeField] private string paramR1 = "Mfp_R1";
        [SerializeField] private string paramR2 = "Mfp_R2";
        [SerializeField] private string paramBlendWeight = "Mfp_BlendWeight";

        [Header("Fallback Blending")]
        [Tooltip("Seconds to blend smoothly between MFP-driven control and normal Unity animation fallback.")]
        [Min(0.01f)] [SerializeField] private float fallbackBlendDurationSec = 0.2f;

        private readonly Dictionary<int, StateFunscriptMapping> _mappingByHash = new Dictionary<int, StateFunscriptMapping>(16);
        private readonly HashSet<int> _validAnimatorFloatHashes = new HashSet<int>();
        private readonly int[] _axisParamHashes = new int[MfpAxisUtility.AxisCount];
        private int _blendParamHash;
        private bool _mappingsBuilt;
        private bool _animatorParamsCached;

        private bool _hasLastState;
        private int _lastFullPathHash;
        private float _lastNormalizedWrapped;
        private int _lastLoopCycle;
        private double _stateBaseNormTime;
        private int _activeLoopRepeats = 1;
        private int _activeLeadInLoops;
        private double _activeTimelineOffsetSec;
        private bool _delayDirty;
        private bool _lastMotionOutputEnabled;
        private bool _menuEventsBound;
        private bool _waitingForTransitionTarget;
        private int _transitionWaitFrames;
        private float _pendingTransitionRampSec;
        private float _pendingTargetCyclePhase01;
        private bool _inTransitionRamp;
        private bool _rampIsNeutralOnly;
        private double _rampDurationSec;
        private double _rampElapsedSec;
        private EncryptedFunscriptPack _activePack;
        private double _activeDurationSec;
        private double _lastValidSpeed = 1.0;

        private bool _basePoseCaptured;
        private Vector3 _baseLocalPosition;
        private Quaternion _baseLocalRotation = Quaternion.identity;

        public float BlendWeight { get; private set; }
        public bool IsMfpControlActive => udpReceiver != null && udpReceiver.IsReceivingActive;
        public EncryptedFunscriptPack ActivePack => _activePack;
        public int ForceSyncCount { get; private set; }
        public bool MotionOutputEnabled => motionOutputEnabled;
        public int DelayOffsetMs => delayOffsetMs;
        public double LastSentTimeSec { get; private set; }
        public bool IsInTransitionRamp => _inTransitionRamp;

        private void Awake()
        {
            ResolveComponentReferences();
            RebuildMappingLookup();
            CaptureStaticBasePoseIfNeeded();
        }

        private void OnEnable()
        {
            ResolveComponentReferences();
            BindMenuEvents();
            RebuildMappingLookup();
            CacheAnimatorFloatParameters();
            CaptureStaticBasePoseIfNeeded();
            _hasLastState = false;
            _activePack = null;
            _inTransitionRamp = false;
            _waitingForTransitionTarget = false;
            _activeTimelineOffsetSec = 0.0;
            BlendWeight = 0f;
        }

        private void OnValidate()
        {
            if (stateMappings != null)
            {
                for (int i = 0; i < stateMappings.Count; i++)
                    stateMappings[i]?.InvalidateHashCache();
            }
            _mappingsBuilt = false;
        }

        private void OnDisable()
        {
            UnbindMenuEvents();
            _inTransitionRamp = false;
            _waitingForTransitionTarget = false;
            if (!_basePoseCaptured || additiveOverAnimatedPose || targetTransform == null)
            {
                BlendWeight = 0f;
            }
            else
            {
                targetTransform.localPosition = _baseLocalPosition;
                targetTransform.localRotation = _baseLocalRotation;
                BlendWeight = 0f;
            }

            if (webSocketServer != null && _activePack != null)
            {
                webSocketServer.SetActivePack(null);
            }
            _activePack = null;
            _hasLastState = false;
        }

        private void Update()
        {
            StepOutboundSync();
        }

        private void LateUpdate()
        {
            StepInboundApply(Time.deltaTime);
        }

        /// <summary>
        /// Programmatic configuration helper (safe for runtime setup and automated verification tests).
        /// </summary>
        public void ConfigureLinks(
            Animator animator,
            MfpOfsWebSocketServer server,
            MfpTCodeUdpReceiver receiver,
            Transform controlledTransform = null,
            bool additiveMode = true)
        {
            targetAnimator = animator;
            webSocketServer = server;
            udpReceiver = receiver;
            targetTransform = controlledTransform;
            additiveOverAnimatedPose = additiveMode;
            _animatorParamsCached = false;
            _basePoseCaptured = false;
            CaptureStaticBasePoseIfNeeded();
            CacheAnimatorFloatParameters();
        }

        public void SetStateMappings(List<StateFunscriptMapping> mappings)
        {
            stateMappings = mappings ?? new List<StateFunscriptMapping>();
            RebuildMappingLookup();
            _hasLastState = false;
        }

        /// <summary>
        /// Forces rebuilding the Animator state-hash lookup table (call after editing stateMappings at runtime).
        /// </summary>
        public void RebuildMappingLookup()
        {
            _mappingByHash.Clear();
            if (stateMappings != null)
            {
                for (int i = 0; i < stateMappings.Count; i++)
                {
                    StateFunscriptMapping m = stateMappings[i];
                    if (m == null || string.IsNullOrWhiteSpace(m.stateName))
                        continue;

                    m.InvalidateHashCache();
                    int hash = m.StateHash;
                    if (hash != 0)
                        _mappingByHash[hash] = m;
                }
            }
            _mappingsBuilt = true;
        }

        /// <summary>
        /// Enables or disables motion playback transmission to MultiFunPlayer (wired to Tab 3 動作開始).
        /// Keeps the WebSocket connection open while pausing device output immediately when disabled.
        /// </summary>
        public void SetMotionOutputEnabled(bool enabled)
        {
            if (motionOutputEnabled == enabled)
                return;

            motionOutputEnabled = enabled;
            if (!motionOutputEnabled && webSocketServer != null && webSocketServer.IsRunning && _activePack != null)
            {
                webSocketServer.ForceSync(LastSentTimeSec, Math.Max(0.01, _lastValidSpeed), isPlaying: false);
                ForceSyncCount++;
            }
            else if (motionOutputEnabled)
            {
                // Force immediate re-sync on next Update when starting motion output.
                _hasLastState = false;
            }
        }

        /// <summary>
        /// Sets the real-time delay offset in milliseconds (-200..+200 ms, 1 ms precision).
        /// -1 ms sends the motion from 1 ms earlier (past); +1 ms sends the motion from 1 ms later (future).
        /// </summary>
        public void SetDelayOffsetMs(int delayMs)
        {
            int clamped = Mathf.Clamp(delayMs, -200, 200);
            if (delayOffsetMs == clamped)
                return;

            delayOffsetMs = clamped;
            _delayDirty = true;
        }

        /// <summary>
        /// Computes the exact MFP playback timestamp (in script-seconds) for a given unwrapped loop
        /// position, unscaled clip duration, effective playback speed, lead-in loops, and real-time delay (ms).
        /// </summary>
        public static double ComputeDelayedScriptTimeSec(
            double unwrappedLoops,
            double unscaledClipDurationSec,
            double effectiveSpeed,
            int leadInLoops,
            int delayMs)
        {
            double baseSec = (unwrappedLoops + Math.Max(0, leadInLoops)) * Math.Max(0.001, unscaledClipDurationSec);
            double speed = Math.Max(0.01, effectiveSpeed);
            double delayClipOffsetSec = (delayMs * 0.001) * speed;
            return Math.Max(0.0, baseSec + delayClipOffsetSec);
        }

        private void HandleMotionTransitionStarted(float durationSec, float targetCyclePhase01)
        {
            _pendingTransitionRampSec = durationSec > 0.05f ? durationSec : motionTransitionRampSec;
            _pendingTargetCyclePhase01 = Mathf.Repeat(targetCyclePhase01, 1f);
            _waitingForTransitionTarget = true;
            _transitionWaitFrames = 0;
        }

        private void HandleMotionTransitionCompleted()
        {
            // Mark ramp ready to hand off immediately on the next StepOutboundSync!
            if (_inTransitionRamp && _rampElapsedSec < _rampDurationSec)
                _rampElapsedSec = _rampDurationSec;
        }

        /// <summary>
        /// Reads the authoritative playback speed multiplier for the current motion.
        /// CRITICAL: Uses SettingsMenuController.CurrentMotionSpeed when available so handoff frames
        /// right after releasing a MotionSpeed=0 hold NEVER see 1-frame-lagged Animator st.speedMultiplier==0
        /// (which previously caused a spurious play_change(false) and SyncOnMediaPlayPause 180-deg phase flip!).
        /// </summary>
        private double ResolveAuthoritativeSpeed(AnimatorStateInfo st)
        {
            if (settingsMenuController != null)
                return Math.Max(0.0, settingsMenuController.CurrentMotionSpeed);

            return Math.Abs(targetAnimator.speed * st.speed * st.speedMultiplier);
        }

        private int[] SampleCurrentStrokerPos0100()
        {
            if (udpReceiver != null && udpReceiver.IsReceivingActive)
            {
                return new[]
                {
                    Mathf.Clamp(Mathf.RoundToInt(udpReceiver.L0 * 100f), 0, 100),
                    Mathf.Clamp(Mathf.RoundToInt(udpReceiver.L1 * 100f), 0, 100),
                    Mathf.Clamp(Mathf.RoundToInt(udpReceiver.L2 * 100f), 0, 100),
                    Mathf.Clamp(Mathf.RoundToInt(udpReceiver.R0 * 100f), 0, 100),
                    Mathf.Clamp(Mathf.RoundToInt(udpReceiver.R1 * 100f), 0, 100),
                    Mathf.Clamp(Mathf.RoundToInt(udpReceiver.R2 * 100f), 0, 100)
                };
            }

            if (webSocketServer != null && webSocketServer.HasActivePack)
                return webSocketServer.EvaluateActiveAxesPos0100(LastSentTimeSec);

            return new[] { 50, 50, 50, 50, 50, 50 };
        }

        /// <summary>
        /// Outbound Unity -> MFP sync step. Completely safe when mappings are empty or packs are null.
        /// Supports 2.0s synchronized motion-switch transitions where all 6 stroker axes glide smoothly
        /// from their current position to the incoming motion's exact initial pose before starting.
        /// </summary>
        public void StepOutboundSync()
        {
            if (webSocketServer == null || !webSocketServer.IsRunning)
                return;
            if (targetAnimator == null || targetAnimator.runtimeAnimatorController == null)
                return;
            if (animatorLayerIndex < 0 || animatorLayerIndex >= targetAnimator.layerCount)
                return;
            if (!_mappingsBuilt)
                RebuildMappingLookup();

            // Gate outbound motion playback when Tab 3 動作開始 is OFF
            if (!motionOutputEnabled)
            {
                if (_lastMotionOutputEnabled && webSocketServer.HasActivePack)
                {
                    webSocketServer.ForceSync(LastSentTimeSec, Math.Max(0.01, _lastValidSpeed), isPlaying: false);
                    ForceSyncCount++;
                }
                _lastMotionOutputEnabled = false;
                _inTransitionRamp = false;
                _waitingForTransitionTarget = false;
                return;
            }

            bool outputJustEnabled = !_lastMotionOutputEnabled;
            _lastMotionOutputEnabled = true;

            bool animInTrans = targetAnimator.IsInTransition(animatorLayerIndex);
            AnimatorStateInfo st = animInTrans
                ? targetAnimator.GetNextAnimatorStateInfo(animatorLayerIndex)
                : targetAnimator.GetCurrentAnimatorStateInfo(animatorLayerIndex);

            // Wait up to 2 frames after OnMotionTransitionStarted so Animator has populated GetNextAnimatorStateInfo
            if (_waitingForTransitionTarget && !animInTrans && _hasLastState && st.fullPathHash == _lastFullPathHash && _transitionWaitFrames < 2)
            {
                _transitionWaitFrames++;
                return;
            }

            StateFunscriptMapping mapping = null;
            if (_mappingByHash.Count > 0)
            {
                if (!_mappingByHash.TryGetValue(st.fullPathHash, out mapping))
                    _mappingByHash.TryGetValue(st.shortNameHash, out mapping);
            }

            EncryptedFunscriptPack desiredPack = (mapping != null && mapping.funscriptPack != null && mapping.funscriptPack.HasAnyValidAxis)
                ? mapping.funscriptPack
                : null;

            bool isExplicitTransition = _waitingForTransitionTarget;
            bool stateChanged = outputJustEnabled || isExplicitTransition || !_hasLastState || (st.fullPathHash != _lastFullPathHash) || (desiredPack != _activePack);

            if (stateChanged)
            {
                int[] curPos = SampleCurrentStrokerPos0100();
                float rampSec = isExplicitTransition
                    ? (_pendingTransitionRampSec > 0.05f ? _pendingTransitionRampSec : motionTransitionRampSec)
                    : 0f;
                bool useTransitionRamp = isExplicitTransition && rampSec > 0.05f;
                _waitingForTransitionTarget = false;
                _transitionWaitFrames = 0;

                if (desiredPack == null)
                {
                    _activePack = null;
                    _activeDurationSec = 0.0;
                    _activeTimelineOffsetSec = 0.0;

                    if (useTransitionRamp && webSocketServer.HasActivePack)
                    {
                        // Gently glide stroker back to 50% neutral over 2.0s instead of snapping when leaving a mapped motion
                        webSocketServer.SetNeutralRampPack("neutral_idle", rampSec, curPos);
                        _inTransitionRamp = true;
                        _rampIsNeutralOnly = true;
                        _rampDurationSec = rampSec;
                        _rampElapsedSec = 0.0;
                        LastSentTimeSec = 0.0;
                        ForceSyncCount++;
                    }
                    else
                    {
                        _inTransitionRamp = false;
                        _rampIsNeutralOnly = false;
                        webSocketServer.SetActivePack(null);
                    }

                    _hasLastState = true;
                    _lastFullPathHash = st.fullPathHash;
                    _lastNormalizedWrapped = Mathf.Repeat(st.normalizedTime, 1.0f);
                    _lastLoopCycle = Mathf.FloorToInt(st.normalizedTime);
                    return;
                }

                double effectiveSpeed = ResolveAuthoritativeSpeed(st);
                bool isPlaying = targetAnimator.enabled && targetAnimator.gameObject.activeInHierarchy && effectiveSpeed > 0.001;
                if (effectiveSpeed > 0.001)
                    _lastValidSpeed = effectiveSpeed;
                double syncSpeed = Math.Max(0.01, _lastValidSpeed);
                double clipDuration = ResolveUnscaledClipDuration(mapping, desiredPack, st, effectiveSpeed);
                float normWrapped = Mathf.Repeat(st.normalizedTime, 1.0f);
                int loopCycle = Mathf.FloorToInt(st.normalizedTime);

                _activePack = desiredPack;
                _activeDurationSec = clipDuration;
                int requestedRepeats = Mathf.Clamp(virtualLoopRepeats, 1, 1200);

                if (useTransitionRamp)
                {
                    // Synchronized 1.0s ramp: all 6 axes glide from curPos (t=0ms) to the incoming motion's
                    // matching within-1-cycle phase (t=1000ms) at speed=1.0, then seamlessly continue at syncSpeed!
                    float targetNorm = settingsMenuController != null
                        ? settingsMenuController.ComputeNormalizedTimeForCyclePhase(
                            _pendingTargetCyclePhase01,
                            settingsMenuController.ActiveSceneIndex,
                            settingsMenuController.ActiveMotionSlotIndex)
                        : 0f;
                    double targetStartOffsetSec = targetNorm * clipDuration;

                    _inTransitionRamp = true;
                    _rampIsNeutralOnly = false;
                    _rampDurationSec = rampSec;
                    _rampElapsedSec = 0.0;
                    _activeLeadInLoops = 0;
                    _activeTimelineOffsetSec = rampSec;
                    _stateBaseNormTime = targetNorm;
                    LastSentTimeSec = 0.0;

                    webSocketServer.SetActivePack(
                        desiredPack,
                        (float)clipDuration,
                        loopRepeats: requestedRepeats,
                        initialTimeSec: 0.0,
                        initialSpeed: 1.0,
                        initialPlaying: true,
                        rampDurationSec: rampSec,
                        rampStartPos0100: curPos,
                        startOffsetSec: targetStartOffsetSec);
                    _activeLoopRepeats = Math.Max(1, webSocketServer.ActiveLoopRepeats);
                    _delayDirty = false;
                    ForceSyncCount++;
                }
                else
                {
                    _inTransitionRamp = false;
                    _rampIsNeutralOnly = false;
                    _activeTimelineOffsetSec = 0.0;
                    _stateBaseNormTime = loopCycle;
                    _activeLeadInLoops = requestedRepeats > 4 ? Mathf.Clamp(monotonicLeadInLoops, 0, Math.Max(0, requestedRepeats / 4)) : 0;

                    double currentTimeSec = ComputeDelayedScriptTimeSec(normWrapped, clipDuration, syncSpeed, _activeLeadInLoops, delayOffsetMs);
                    LastSentTimeSec = currentTimeSec;
                    webSocketServer.SetActivePack(
                        desiredPack,
                        (float)clipDuration,
                        loopRepeats: requestedRepeats,
                        initialTimeSec: currentTimeSec,
                        initialSpeed: syncSpeed,
                        initialPlaying: isPlaying);
                    _activeLoopRepeats = Math.Max(1, webSocketServer.ActiveLoopRepeats);
                    if (_activeLeadInLoops >= _activeLoopRepeats - 1)
                    {
                        _activeLeadInLoops = 0;
                        currentTimeSec = ComputeDelayedScriptTimeSec(normWrapped, clipDuration, syncSpeed, 0, delayOffsetMs);
                        LastSentTimeSec = currentTimeSec;
                        webSocketServer.ForceSync(currentTimeSec, syncSpeed, isPlaying);
                    }
                    _delayDirty = false;
                    ForceSyncCount++;
                }

                _hasLastState = true;
                _lastFullPathHash = st.fullPathHash;
                _lastNormalizedWrapped = normWrapped;
                _lastLoopCycle = loopCycle;
                return;
            }

            // Advance active 1.0s transition ramp until both ramp duration and SettingsMenuController hold complete
            if (_inTransitionRamp)
            {
                _rampElapsedSec += Mathf.Max(0f, Time.deltaTime);
                bool menuStillHolding = settingsMenuController != null && settingsMenuController.IsMotionTransitionHoldActive;
                bool rampDone = _rampElapsedSec >= _rampDurationSec && !menuStillHolding;

                if (!rampDone)
                {
                    double tRamp = Math.Min(_rampElapsedSec, _rampDurationSec);
                    LastSentTimeSec = tRamp;
                    webSocketServer.UpdatePlaybackState(tRamp, speed: 1.0, isPlaying: true);
                    return;
                }

                _inTransitionRamp = false;
                if (_rampIsNeutralOnly || _activePack == null)
                {
                    _rampIsNeutralOnly = false;
                    LastSentTimeSec = _rampDurationSec;
                    webSocketServer.ForceSync(_rampDurationSec, speed: 1.0, isPlaying: false);
                    return;
                }

                // Handoff at exact t = rampDurationSec (incoming motion locked at targetNormTime) -> ZERO jump,
                // ZERO spurious play_change(false), and EXACT authoritative BPM speed!
                AnimatorStateInfo liveSt = targetAnimator.GetCurrentAnimatorStateInfo(animatorLayerIndex);
                double handoffSpeed = ResolveAuthoritativeSpeed(liveSt);
                bool handoffPlaying = targetAnimator.enabled && targetAnimator.gameObject.activeInHierarchy && handoffSpeed > 0.001;
                if (handoffSpeed > 0.001)
                    _lastValidSpeed = handoffSpeed;
                double syncSpd = Math.Max(0.01, _lastValidSpeed);
                _stateBaseNormTime = liveSt.normalizedTime;
                double handoffTimeSec = Math.Max(0.0, _activeTimelineOffsetSec + ComputeDelayedScriptTimeSec(0.0, _activeDurationSec, syncSpd, 0, delayOffsetMs));
                LastSentTimeSec = handoffTimeSec;
                webSocketServer.PushTimeUpdateImmediate(handoffTimeSec, syncSpd, handoffPlaying);
                _delayDirty = false;
                _lastFullPathHash = liveSt.fullPathHash;
                _lastNormalizedWrapped = Mathf.Repeat(liveSt.normalizedTime, 1.0f);
                _lastLoopCycle = Mathf.FloorToInt(liveSt.normalizedTime);
                return;
            }

            if (_activePack == null)
                return;

            // Steady-state monotonic tracking
            double steadyEffSpeed = ResolveAuthoritativeSpeed(st);
            bool steadyPlaying = targetAnimator.enabled && targetAnimator.gameObject.activeInHierarchy && steadyEffSpeed > 0.001;
            if (steadyEffSpeed > 0.001)
                _lastValidSpeed = steadyEffSpeed;
            double steadySyncSpeed = Math.Max(0.01, _lastValidSpeed);
            double steadyClipDur = ResolveUnscaledClipDuration(mapping, _activePack, st, steadyEffSpeed);
            float steadyNormWrapped = Mathf.Repeat(st.normalizedTime, 1.0f);
            int steadyLoopCycle = Mathf.FloorToInt(st.normalizedTime);

            double unwrappedLoops = st.normalizedTime - _stateBaseNormTime;
            bool needsHorizonWrap = (unwrappedLoops + _activeLeadInLoops) < -0.05 ||
                                    (unwrappedLoops + _activeLeadInLoops) >= (_activeLoopRepeats - 1);
            if (needsHorizonWrap)
            {
                _stateBaseNormTime = steadyLoopCycle;
                double currentTimeSec = Math.Max(0.0, _activeTimelineOffsetSec + ComputeDelayedScriptTimeSec(steadyNormWrapped, steadyClipDur, steadySyncSpeed, _activeLeadInLoops, delayOffsetMs));
                LastSentTimeSec = currentTimeSec;
                webSocketServer.ForceSync(currentTimeSec, steadySyncSpeed, steadyPlaying);
                _delayDirty = false;
                ForceSyncCount++;
            }
            else
            {
                double currentTimeSec = Math.Max(0.0, _activeTimelineOffsetSec + ComputeDelayedScriptTimeSec(Math.Max(0.0, unwrappedLoops), steadyClipDur, steadySyncSpeed, _activeLeadInLoops, delayOffsetMs));
                LastSentTimeSec = currentTimeSec;
                if (_delayDirty)
                {
                    webSocketServer.PushTimeUpdateImmediate(currentTimeSec, steadySyncSpeed, steadyPlaying);
                    _delayDirty = false;
                }
                else
                {
                    webSocketServer.UpdatePlaybackState(currentTimeSec, steadySyncSpeed, steadyPlaying);
                }
            }

            _hasLastState = true;
            _lastFullPathHash = st.fullPathHash;
            _lastNormalizedWrapped = steadyNormWrapped;
            _lastLoopCycle = steadyLoopCycle;
        }

        /// <summary>
        /// Inbound MFP -> Unity application and smooth fallback step (called in LateUpdate).
        /// </summary>
        public void StepInboundApply(float deltaTime)
        {
            float dt = Mathf.Max(0f, deltaTime);
            bool receiving = udpReceiver != null && udpReceiver.IsReceivingActive;

            float blendDur = Mathf.Max(0.01f, fallbackBlendDurationSec);
            float targetWeight = receiving ? 1f : 0f;
            float maxDelta = dt / blendDur;
            BlendWeight = Mathf.MoveTowards(BlendWeight, targetWeight, maxDelta);

            float l0 = udpReceiver != null ? udpReceiver.L0 : 0.5f;
            float l1 = udpReceiver != null ? udpReceiver.L1 : 0.5f;
            float l2 = udpReceiver != null ? udpReceiver.L2 : 0.5f;
            float r0 = udpReceiver != null ? udpReceiver.R0 : 0.5f;
            float r1 = udpReceiver != null ? udpReceiver.R1 : 0.5f;
            float r2 = udpReceiver != null ? udpReceiver.R2 : 0.5f;

            // 1) Optional Transform local offset (with smooth 0.2s blend to/from normal Unity animation)
            if (targetTransform != null)
            {
                if (!additiveOverAnimatedPose && !_basePoseCaptured)
                    CaptureStaticBasePoseIfNeeded();

                if (BlendWeight > 0.0001f)
                {
                    float dL0 = (l0 - 0.5f) * 2f;
                    float dL1 = (l1 - 0.5f) * 2f;
                    float dL2 = (l2 - 0.5f) * 2f;
                    float dR0 = (r0 - 0.5f) * 2f;
                    float dR1 = (r1 - 0.5f) * 2f;
                    float dR2 = (r2 - 0.5f) * 2f;

                    Vector3 posOffset = new Vector3(
                        dL2 * swayAmplitudeMeters,
                        dL0 * strokeAmplitudeMeters,
                        dL1 * surgeAmplitudeMeters) * BlendWeight;

                    Quaternion rotOffset = Quaternion.Euler(
                        dR2 * pitchAmplitudeDeg * BlendWeight,
                        dR0 * twistAmplitudeDeg * BlendWeight,
                        dR1 * rollAmplitudeDeg * BlendWeight);

                    if (additiveOverAnimatedPose)
                    {
                        targetTransform.localPosition += posOffset;
                        targetTransform.localRotation *= rotOffset;
                    }
                    else
                    {
                        targetTransform.localPosition = _baseLocalPosition + posOffset;
                        targetTransform.localRotation = _baseLocalRotation * rotOffset;
                    }
                }
                else if (!additiveOverAnimatedPose && _basePoseCaptured)
                {
                    targetTransform.localPosition = _baseLocalPosition;
                    targetTransform.localRotation = _baseLocalRotation;
                }
            }

            // 2) Optional Animator float parameters (only writes parameters verified to exist)
            if (writeAnimatorParameters && targetAnimator != null && targetAnimator.runtimeAnimatorController != null)
            {
                if (!_animatorParamsCached)
                    CacheAnimatorFloatParameters();

                WriteAnimatorFloatIfExists(_axisParamHashes[0], Mathf.Lerp(0.5f, l0, BlendWeight));
                WriteAnimatorFloatIfExists(_axisParamHashes[1], Mathf.Lerp(0.5f, l1, BlendWeight));
                WriteAnimatorFloatIfExists(_axisParamHashes[2], Mathf.Lerp(0.5f, l2, BlendWeight));
                WriteAnimatorFloatIfExists(_axisParamHashes[3], Mathf.Lerp(0.5f, r0, BlendWeight));
                WriteAnimatorFloatIfExists(_axisParamHashes[4], Mathf.Lerp(0.5f, r1, BlendWeight));
                WriteAnimatorFloatIfExists(_axisParamHashes[5], Mathf.Lerp(0.5f, r2, BlendWeight));
                WriteAnimatorFloatIfExists(_blendParamHash, BlendWeight);
            }
        }

        /// <summary>
        /// Resolves the UNSCALED single-loop clip duration (seconds) matching the Funscript's at-timestamps.
        /// CRITICAL: Unity's AnimatorStateInfo.length returns (clipLength / speedMultiplier) when
        /// speedParameterActive is enabled, so pack.DurationSec MUST take precedence over raw st.length!
        /// </summary>
        private static double ResolveUnscaledClipDuration(
            StateFunscriptMapping mapping,
            EncryptedFunscriptPack pack,
            AnimatorStateInfo st,
            double effectiveSpeed)
        {
            if (mapping != null && mapping.durationOverrideSec > 0.001f)
                return mapping.durationOverrideSec;

            if (pack != null && pack.DurationSec > 0.001f)
                return pack.DurationSec;

            if (st.length > 0.001f && !float.IsInfinity(st.length) && !float.IsNaN(st.length))
            {
                double unscaleFactor = effectiveSpeed > 0.001 ? effectiveSpeed : 1.0;
                return st.length * unscaleFactor;
            }

            return 1.0;
        }

        private void ResolveComponentReferences()
        {
            if (targetAnimator == null)
                targetAnimator = GetComponent<Animator>() ?? GetComponentInChildren<Animator>(true);
            if (webSocketServer == null)
                webSocketServer = GetComponent<MfpOfsWebSocketServer>() ?? FindFirstObjectByType<MfpOfsWebSocketServer>(FindObjectsInactive.Include);
            if (udpReceiver == null)
                udpReceiver = GetComponent<MfpTCodeUdpReceiver>() ?? FindFirstObjectByType<MfpTCodeUdpReceiver>(FindObjectsInactive.Include);
            if (settingsMenuController == null)
                settingsMenuController = FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
        }

        private void BindMenuEvents()
        {
            if (_menuEventsBound || settingsMenuController == null)
                return;
            settingsMenuController.OnMotionTransitionStarted += HandleMotionTransitionStarted;
            settingsMenuController.OnMotionTransitionCompleted += HandleMotionTransitionCompleted;
            _menuEventsBound = true;
        }

        private void UnbindMenuEvents()
        {
            if (!_menuEventsBound || settingsMenuController == null)
                return;
            settingsMenuController.OnMotionTransitionStarted -= HandleMotionTransitionStarted;
            settingsMenuController.OnMotionTransitionCompleted -= HandleMotionTransitionCompleted;
            _menuEventsBound = false;
        }

        private void CaptureStaticBasePoseIfNeeded()
        {
            if (targetTransform != null && !additiveOverAnimatedPose)
            {
                _baseLocalPosition = targetTransform.localPosition;
                _baseLocalRotation = targetTransform.localRotation;
                _basePoseCaptured = true;
            }
        }

        private void CacheAnimatorFloatParameters()
        {
            _validAnimatorFloatHashes.Clear();
            _axisParamHashes[0] = string.IsNullOrEmpty(paramL0) ? 0 : Animator.StringToHash(paramL0);
            _axisParamHashes[1] = string.IsNullOrEmpty(paramL1) ? 0 : Animator.StringToHash(paramL1);
            _axisParamHashes[2] = string.IsNullOrEmpty(paramL2) ? 0 : Animator.StringToHash(paramL2);
            _axisParamHashes[3] = string.IsNullOrEmpty(paramR0) ? 0 : Animator.StringToHash(paramR0);
            _axisParamHashes[4] = string.IsNullOrEmpty(paramR1) ? 0 : Animator.StringToHash(paramR1);
            _axisParamHashes[5] = string.IsNullOrEmpty(paramR2) ? 0 : Animator.StringToHash(paramR2);
            _blendParamHash = string.IsNullOrEmpty(paramBlendWeight) ? 0 : Animator.StringToHash(paramBlendWeight);

            if (targetAnimator != null && targetAnimator.runtimeAnimatorController != null)
            {
                AnimatorControllerParameter[] ps = targetAnimator.parameters;
                for (int i = 0; i < ps.Length; i++)
                {
                    if (ps[i].type == AnimatorControllerParameterType.Float)
                        _validAnimatorFloatHashes.Add(ps[i].nameHash);
                }
            }
            _animatorParamsCached = true;
        }

        private void WriteAnimatorFloatIfExists(int hash, float value)
        {
            if (hash != 0 && _validAnimatorFloatHashes.Contains(hash))
                targetAnimator.SetFloat(hash, value);
        }
    }
}
