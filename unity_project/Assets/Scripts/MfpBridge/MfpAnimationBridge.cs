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

        [Header("Intiface Central Direct Sync (Single-Axis Fallback when MFP Idle)")]
        [SerializeField] private IntifaceButtplugClient intifaceClient;
        [Tooltip("Allow background auto-connect & direct Buttplug v3 LinearCmd output when MFP is not connected.")]
        [SerializeField] private bool enableIntifaceDirect = true;
        [Range(0f, 1f)] [SerializeField] private float intifaceMinRange = 0.0f;
        [Range(0f, 1f)] [SerializeField] private float intifaceMaxRange = 1.0f;
        [SerializeField] private bool intifaceInvertL0 = false;
        [Tooltip("BLE-safe minimum LinearCmd interval in seconds (0.05s=20Hz .. 0.0667s=15Hz; default 0.06s ~= 16.7Hz).")]
        [Range(0.05f, 0.10f)] [SerializeField] private float intifaceSendIntervalSec = 0.06f;
        [Tooltip("Keyframe-driven LinearCmd mode (Recommended for The Handy FW4+ / Intiface Central): sends ONE smooth hardware-interpolated stroke per Funscript turnaround (zero intermediate micro-stepping), with single-axis narrow-span expansion & asymmetric rise balancing.")]
        [SerializeField] private bool intifaceKeyframeDrivenMode = true;
        [Tooltip("Smooth transition duration (seconds) after motion switches to prevent sudden stroker jumps.")]
        [Range(0.05f, 1.50f)] [SerializeField] private float intifaceTransitionFadeSec = 0.35f;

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

        private const double InitialStreamTimeSec = 5.0;
        private const double MaxMonotonicStreamSec = 75000.0;
        private const string LiveStreamMediaId = "milltina_live";

        private bool _hasLastState;
        private int _lastFullPathHash;
        private float _lastNormalizedWrapped;
        private int _lastLoopCycle;
        private double _stateBaseNormTime;
        private int _activeLoopRepeats = 1;
        private bool _streamInitialized;
        private double _streamAnchorSec = InitialStreamTimeSec;
        private double _pendingTransitionBlendSec;
        private bool _hasPendingExplicitTransition;
        private bool _delayDirty;
        private bool _lastMotionOutputEnabled;
        private bool _menuEventsBound;
        private EncryptedFunscriptPack _activePack;
        private double _activeDurationSec;
        private double _activeVirtualDurationSec;
        private double _lastValidSpeed = 1.0;

        private bool _basePoseCaptured;
        private Vector3 _baseLocalPosition;
        private Quaternion _baseLocalRotation = Quaternion.identity;

        // Intiface Direct Keyframe/Look-Ahead & Smooth Transition state (zero-GC)
        private float _intifaceSendAccumSec;
        private float _intifaceTimeSinceLastSendSec = 10f;
        private bool _intifaceTransitionActive;
        private float _intifaceTransitionElapsedSec;
        private float _intifaceTransitionStartPos01 = 0.5f;
        private float _intifaceTransitionTargetPos01 = 0.5f;
        private float _intifaceTransitionDurationSec = 0.35f;
        private float _lastIntifaceSentPos01 = 0.5f;
        private bool _hasSentIntifaceOnce;
        private bool _intifaceStrokeInFlight;
        private float _intifaceStrokeRemainingWallSec;
        private int _intifaceLastKeyframeIndex = -1;
        private double _intifaceLastDispatchedSpeed = -1.0;
        private float _intifaceLastDispatchedMinRange = -1f;
        private float _intifaceLastDispatchedMaxRange = -1f;
        private bool _intifaceLastDispatchedInvert;
        private bool _intifaceWasPlaying;
        private bool _intifaceNeedsSmoothEntry;
        private double _lastCycleTimeSec;
        private double _lastCycleDurationSec;
        private double _lastCycleSpeed = 1.0;
        private bool _lastCyclePlaying;

        public float BlendWeight { get; private set; }
        public bool IsMfpControlActive => udpReceiver != null && udpReceiver.IsReceivingActive;
        public bool IsMfpPriorityActive =>
            (webSocketServer != null && webSocketServer.IsClientConnected) ||
            (udpReceiver != null && udpReceiver.IsReceivingActive);
        public bool EnableIntifaceDirect => enableIntifaceDirect;
        public float IntifaceMinRange => intifaceMinRange;
        public float IntifaceMaxRange => intifaceMaxRange;
        public bool IntifaceInvertL0 => intifaceInvertL0;
        public IntifaceButtplugClient IntifaceClient => intifaceClient;
        public bool IsIntifaceDeviceConnected =>
            enableIntifaceDirect && intifaceClient != null && intifaceClient.IsHandshakeComplete && intifaceClient.HasLinearDevice;
        public bool IsIntifaceDirectDriving { get; private set; }
        public float LastIntifaceL0 { get; private set; } = 0.5f;
        public EncryptedFunscriptPack ActivePack => _activePack;
        public int ForceSyncCount { get; private set; }
        public bool MotionOutputEnabled => motionOutputEnabled;
        public int DelayOffsetMs => delayOffsetMs;
        public double LastSentTimeSec { get; private set; }
        public bool IsInTransitionRamp => false;

        private void Awake()
        {
            ResolveComponentReferences();
            RebuildMappingLookup();
            CaptureStaticBasePoseIfNeeded();
        }

        private void OnEnable()
        {
            ResolveComponentReferences();
            if (MfpPlatformGuard.IsDeviceSyncOmitted)
            {
                if (webSocketServer != null) webSocketServer.StopServer();
                if (udpReceiver != null) udpReceiver.StopReceiver();
                if (intifaceClient != null)
                {
                    intifaceClient.IsPausedByExternalPriority = true;
                    intifaceClient.StopClient();
                }
                IsIntifaceDirectDriving = false;
                if (Application.isPlaying)
                    enabled = false;
                return;
            }
            BindMenuEvents();
            RebuildMappingLookup();
            CacheAnimatorFloatParameters();
            CaptureStaticBasePoseIfNeeded();
            _hasLastState = false;
            _activePack = null;
            _streamInitialized = false;
            _streamAnchorSec = InitialStreamTimeSec;
            _hasPendingExplicitTransition = false;
            _pendingTransitionBlendSec = 0f;
            LastSentTimeSec = 0.0;
            BlendWeight = 0f;
            _intifaceSendAccumSec = 0f;
            _intifaceTimeSinceLastSendSec = 10f;
            _intifaceTransitionActive = false;
            _intifaceTransitionElapsedSec = 0f;
            _intifaceTransitionStartPos01 = 0.5f;
            _intifaceTransitionTargetPos01 = 0.5f;
            _intifaceTransitionDurationSec = 0.35f;
            _lastIntifaceSentPos01 = 0.5f;
            _hasSentIntifaceOnce = false;
            _intifaceStrokeInFlight = false;
            _intifaceStrokeRemainingWallSec = 0f;
            _intifaceLastKeyframeIndex = -1;
            _intifaceLastDispatchedSpeed = -1.0;
            _intifaceLastDispatchedMinRange = -1f;
            _intifaceLastDispatchedMaxRange = -1f;
            _intifaceLastDispatchedInvert = false;
            _intifaceWasPlaying = false;
            _intifaceNeedsSmoothEntry = false;
            IsIntifaceDirectDriving = false;
            LastIntifaceL0 = 0.5f;
            SyncIntifaceClientPriorityState();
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
            _hasPendingExplicitTransition = false;
            _pendingTransitionBlendSec = 0f;
            _streamInitialized = false;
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
            bool hadActiveIntiface = _intifaceWasPlaying || _intifaceStrokeInFlight || IsIntifaceDirectDriving;
            ResetIntifaceInFlightState();
            IsIntifaceDirectDriving = false;
            if (intifaceClient != null)
            {
                if (hadActiveIntiface || intifaceClient.IsHandshakeComplete)
                    intifaceClient.RequestStopAllDevices();
                intifaceClient.IsPausedByExternalPriority = true;
            }
        }

        private void Update()
        {
            if (MfpPlatformGuard.IsDeviceSyncOmitted)
                return;
            StepOutboundSync();
            StepIntifaceDirectOutbound(Time.deltaTime);
        }

        private void LateUpdate()
        {
            if (MfpPlatformGuard.IsDeviceSyncOmitted)
                return;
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

        public void ConfigureIntifaceClient(
            IntifaceButtplugClient client,
            bool enabled = true,
            float minRange = 0.0f,
            float maxRange = 1.0f,
            bool invertL0 = false,
            float sendIntervalSec = 0.06f,
            float transitionFadeSec = 0.35f)
        {
            intifaceClient = client;
            enableIntifaceDirect = enabled;
            SetIntifaceRange(minRange, maxRange);
            intifaceInvertL0 = invertL0;
            intifaceSendIntervalSec = Mathf.Clamp(sendIntervalSec, 0.05f, 0.10f);
            intifaceTransitionFadeSec = Mathf.Clamp(transitionFadeSec, 0.05f, 1.50f);
            SyncIntifaceClientPriorityState();
        }

        public void SetIntifaceDirectEnabled(bool enabled)
        {
            enableIntifaceDirect = enabled;
            if (!enableIntifaceDirect)
                IsIntifaceDirectDriving = false;
            SyncIntifaceClientPriorityState();
        }

        public void SetIntifaceRange(float minRange, float maxRange)
        {
            float lo = Mathf.Clamp01(Mathf.Min(minRange, maxRange));
            float hi = Mathf.Clamp01(Mathf.Max(minRange, maxRange));
            intifaceMinRange = lo;
            intifaceMaxRange = hi;
        }

        public void SetIntifaceInvertL0(bool invert)
        {
            intifaceInvertL0 = invert;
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
            if (!motionOutputEnabled)
            {
                if (webSocketServer != null && webSocketServer.IsRunning && _activePack != null)
                {
                    webSocketServer.ForceSync(LastSentTimeSec, Math.Max(0.01, _lastValidSpeed), isPlaying: false);
                    ForceSyncCount++;
                }
                if (intifaceClient != null && (_intifaceWasPlaying || _intifaceStrokeInFlight || IsIntifaceDirectDriving))
                {
                    ResetIntifaceInFlightState();
                    IsIntifaceDirectDriving = false;
                    intifaceClient.RequestStopAllDevices();
                }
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
            _pendingTransitionBlendSec = durationSec > 0.02f ? durationSec : motionTransitionRampSec;
            _hasPendingExplicitTransition = true;
        }

        private void HandleMotionTransitionCompleted()
        {
            // Continuous in-place morph flows seamlessly into steady-state with zero handoff step!
        }

        /// <summary>
        /// Reads the authoritative playback speed multiplier for the current motion.
        /// Uses SettingsMenuController.CurrentMotionSpeed when available so speed updates
        /// apply instantaneously with zero 1-frame Animator lag.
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

        private static double WrapPositiveMod(double value, double period)
        {
            if (period <= 1e-6) return 0.0;
            double m = value % period;
            return m < 0.0 ? m + period : m;
        }

        /// <summary>
        /// Continuous monotonic outbound Unity -> MFP sync step.
        /// Uses a single unbroken virtual OFS stream ("milltina_live") so motion &amp; scene switches update
        /// scripts IN-PLACE via funscript_change anchored at the live monotonic timestamp with a smooth 1.0s
        /// cubic Hermite morph directly onto the live incoming waveform (ZERO project_change, ZERO media_change,
        /// ZERO backward seek, ZERO SyncOnSeek brake, ZERO initial-pose detour, ZERO uncommanded strokes!).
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
                _hasPendingExplicitTransition = false;
                _pendingTransitionBlendSec = 0f;
                return;
            }

            bool outputJustEnabled = !_lastMotionOutputEnabled;
            _lastMotionOutputEnabled = true;

            bool animInTrans = targetAnimator.IsInTransition(animatorLayerIndex);
            AnimatorStateInfo st = animInTrans
                ? targetAnimator.GetNextAnimatorStateInfo(animatorLayerIndex)
                : targetAnimator.GetCurrentAnimatorStateInfo(animatorLayerIndex);

            StateFunscriptMapping mapping = null;
            if (_mappingByHash.Count > 0)
            {
                if (!_mappingByHash.TryGetValue(st.fullPathHash, out mapping))
                    _mappingByHash.TryGetValue(st.shortNameHash, out mapping);
            }

            EncryptedFunscriptPack desiredPack = (mapping != null && mapping.funscriptPack != null && mapping.funscriptPack.HasAnyValidAxis)
                ? mapping.funscriptPack
                : null;

            bool isExplicitTransition = _hasPendingExplicitTransition;
            bool stateChanged = outputJustEnabled || isExplicitTransition || !_hasLastState || !_streamInitialized ||
                                (st.fullPathHash != _lastFullPathHash) || (desiredPack != _activePack);

            if (stateChanged)
            {
                int[] curPos = _streamInitialized ? SampleCurrentStrokerPos0100() : null;
                double blendWallSec = (isExplicitTransition && _streamInitialized && !outputJustEnabled)
                    ? (_pendingTransitionBlendSec > 0.02f ? _pendingTransitionBlendSec : motionTransitionRampSec)
                    : 0.0;
                _hasPendingExplicitTransition = false;
                _pendingTransitionBlendSec = 0f;

                bool needHardReset = !_streamInitialized || !webSocketServer.HasActivePack || LastSentTimeSec > MaxMonotonicStreamSec;
                double anchorTimeSec = needHardReset ? InitialStreamTimeSec : Math.Max(InitialStreamTimeSec, LastSentTimeSec);

                double effectiveSpeed = ResolveAuthoritativeSpeed(st);
                bool isPlaying = targetAnimator.enabled && targetAnimator.gameObject.activeInHierarchy && effectiveSpeed > 0.001;
                if (effectiveSpeed > 0.001)
                    _lastValidSpeed = effectiveSpeed;
                double syncSpeed = Math.Max(0.01, _lastValidSpeed);
                float normWrapped = Mathf.Repeat(st.normalizedTime, 1.0f);
                int loopCycle = Mathf.FloorToInt(st.normalizedTime);

                if (desiredPack == null)
                {
                    _activePack = null;
                    _activeDurationSec = 0.0;
                    _activeLoopRepeats = 1;

                    if (_streamInitialized && webSocketServer.HasActivePack)
                    {
                        double neutralBlendSec = blendWallSec > 0.02 ? blendWallSec : motionTransitionRampSec;
                        webSocketServer.TransitionToNeutralInPlace(
                            anchorTimeSec,
                            playbackSpeed: 1.0,
                            isPlaying: true,
                            blendScriptSpanSec: neutralBlendSec,
                            curPos0100: curPos,
                            forceFullSessionReset: false,
                            streamMediaId: LiveStreamMediaId);
                        _streamAnchorSec = anchorTimeSec;
                        LastSentTimeSec = anchorTimeSec;
                        ForceSyncCount++;
                    }

                    _hasLastState = true;
                    _lastFullPathHash = st.fullPathHash;
                    _lastNormalizedWrapped = normWrapped;
                    _lastLoopCycle = loopCycle;
                    return;
                }

                double clipDuration = ResolveUnscaledClipDuration(mapping, desiredPack, st, effectiveSpeed);
                double virtualLoopDuration = ResolveNormalizedVirtualLoopDuration(clipDuration);
                double mfpSpeed = Math.Max(0.01, syncSpeed * (virtualLoopDuration / Math.Max(0.001, clipDuration)));
                int requestedRepeats = Mathf.Clamp(virtualLoopRepeats, 1, 30);
                double delayClipOffsetSec = (delayOffsetMs * 0.001) * mfpSpeed;
                double liveVirtualSec = normWrapped * virtualLoopDuration;
                double targetClipStartSec = WrapPositiveMod(liveVirtualSec + delayClipOffsetSec, virtualLoopDuration);
                double blendScriptSpanSec = blendWallSec > 0.02 ? (blendWallSec * mfpSpeed) : 0.0;

                _activePack = desiredPack;
                _activeDurationSec = clipDuration;
                _activeVirtualDurationSec = virtualLoopDuration;
                _stateBaseNormTime = st.normalizedTime;
                _streamAnchorSec = anchorTimeSec - delayClipOffsetSec;
                LastSentTimeSec = anchorTimeSec;

                webSocketServer.TransitionToPackInPlace(
                    desiredPack,
                    singleLoopDurationSec: clipDuration,
                    loopRepeats: requestedRepeats,
                    anchorTimeSec: anchorTimeSec,
                    playbackSpeed: mfpSpeed,
                    isPlaying: isPlaying,
                    blendScriptSpanSec: blendScriptSpanSec,
                    curPos0100: curPos,
                    clipStartOffsetSec: targetClipStartSec,
                    forceFullSessionReset: needHardReset,
                    streamMediaId: LiveStreamMediaId,
                    virtualLoopDurationSec: virtualLoopDuration);

                _streamInitialized = true;
                _activeLoopRepeats = Math.Max(1, webSocketServer.ActiveLoopRepeats);
                _delayDirty = false;
                ForceSyncCount++;

                _hasLastState = true;
                _lastFullPathHash = st.fullPathHash;
                _lastNormalizedWrapped = normWrapped;
                _lastLoopCycle = loopCycle;
                _lastCycleTimeSec = targetClipStartSec;
                _lastCycleDurationSec = virtualLoopDuration;
                _lastCycleSpeed = mfpSpeed;
                _lastCyclePlaying = isPlaying;
                BeginIntifaceMotionTransition();
                return;
            }

            if (_activePack == null)
            {
                _lastCyclePlaying = false;
                _lastCycleDurationSec = 0.0;
                // Advance monotonic clock cleanly while holding 50% neutral on unmapped motions
                if (_streamInitialized && webSocketServer.HasActivePack)
                {
                    LastSentTimeSec = Math.Max(InitialStreamTimeSec, LastSentTimeSec + Mathf.Max(0f, Time.deltaTime));
                    webSocketServer.UpdatePlaybackState(LastSentTimeSec, speed: 1.0, isPlaying: true);
                }
                return;
            }

            // Steady-state continuous monotonic tracking (works identically both during 1.0s morph and forever after!)
            double steadyEffSpeed = ResolveAuthoritativeSpeed(st);
            bool steadyPlaying = targetAnimator.enabled && targetAnimator.gameObject.activeInHierarchy && steadyEffSpeed > 0.001;
            if (steadyEffSpeed > 0.001)
                _lastValidSpeed = steadyEffSpeed;
            double steadySyncSpeed = Math.Max(0.01, _lastValidSpeed);
            double steadyClipDur = ResolveUnscaledClipDuration(mapping, _activePack, st, steadyEffSpeed);
            double steadyVirtualDur = _activeVirtualDurationSec > 0.001 ? _activeVirtualDurationSec : ResolveNormalizedVirtualLoopDuration(steadyClipDur);
            double steadyMfpSpeed = Math.Max(0.01, steadySyncSpeed * (steadyVirtualDur / Math.Max(0.001, steadyClipDur)));
            float steadyNormWrapped = Mathf.Repeat(st.normalizedTime, 1.0f);
            int steadyLoopCycle = Mathf.FloorToInt(st.normalizedTime);

            double unwrappedLoops = st.normalizedTime - _stateBaseNormTime;
            bool needsHorizonExtend = unwrappedLoops < -0.05 || unwrappedLoops >= Math.Max(1, _activeLoopRepeats - 4) || LastSentTimeSec > MaxMonotonicStreamSec;
            if (needsHorizonExtend)
            {
                bool wrapToStart = LastSentTimeSec > MaxMonotonicStreamSec;
                double extendAnchorSec = wrapToStart ? InitialStreamTimeSec : Math.Max(InitialStreamTimeSec, LastSentTimeSec);
                double delayOff = (delayOffsetMs * 0.001) * steadyMfpSpeed;
                double liveVirtualSec = steadyNormWrapped * steadyVirtualDur;
                double targetClipStartSec = WrapPositiveMod(liveVirtualSec + delayOff, steadyVirtualDur);
                int requestedRepeats = Mathf.Clamp(virtualLoopRepeats, 1, 30);

                _stateBaseNormTime = st.normalizedTime;
                _streamAnchorSec = extendAnchorSec - delayOff;
                LastSentTimeSec = extendAnchorSec;

                webSocketServer.TransitionToPackInPlace(
                    _activePack,
                    singleLoopDurationSec: steadyClipDur,
                    loopRepeats: requestedRepeats,
                    anchorTimeSec: extendAnchorSec,
                    playbackSpeed: steadyMfpSpeed,
                    isPlaying: steadyPlaying,
                    blendScriptSpanSec: 0.0,
                    curPos0100: null,
                    clipStartOffsetSec: targetClipStartSec,
                    forceFullSessionReset: wrapToStart,
                    streamMediaId: LiveStreamMediaId,
                    virtualLoopDurationSec: steadyVirtualDur);
                _activeLoopRepeats = Math.Max(1, webSocketServer.ActiveLoopRepeats);
                _delayDirty = false;
                ForceSyncCount++;
            }
            else
            {
                double delayClipOffsetSec = (delayOffsetMs * 0.001) * steadyMfpSpeed;
                double currentTimeSec = Math.Max(0.0, _streamAnchorSec + Math.Max(0.0, unwrappedLoops) * steadyVirtualDur + delayClipOffsetSec);
                LastSentTimeSec = currentTimeSec;
                if (_delayDirty)
                {
                    webSocketServer.PushTimeUpdateImmediate(currentTimeSec, steadyMfpSpeed, steadyPlaying);
                    _delayDirty = false;
                }
                else
                {
                    webSocketServer.UpdatePlaybackState(currentTimeSec, steadyMfpSpeed, steadyPlaying);
                }
            }

            _hasLastState = true;
            _lastFullPathHash = st.fullPathHash;
            _lastNormalizedWrapped = steadyNormWrapped;
            _lastLoopCycle = steadyLoopCycle;
            double steadyDelayOff = (delayOffsetMs * 0.001) * steadyMfpSpeed;
            _lastCycleTimeSec = WrapPositiveMod(steadyNormWrapped * steadyVirtualDur + steadyDelayOff, steadyVirtualDur);
            _lastCycleDurationSec = steadyVirtualDur;
            _lastCycleSpeed = steadyMfpSpeed;
            _lastCyclePlaying = steadyPlaying;
        }

        private void BeginIntifaceMotionTransition()
        {
            _intifaceTransitionActive = true;
            _intifaceTransitionElapsedSec = 0f;
            _intifaceTransitionStartPos01 = _hasSentIntifaceOnce ? LastIntifaceL0 : 0.5f;
            _intifaceTransitionTargetPos01 = _intifaceTransitionStartPos01;
            _intifaceTransitionDurationSec = Mathf.Max(0.05f, intifaceTransitionFadeSec);
            _intifaceNeedsSmoothEntry = true;
            _intifaceStrokeInFlight = false;
            _intifaceStrokeRemainingWallSec = 0f;
            _intifaceLastKeyframeIndex = -1;
        }

        private float ApplyIntifaceRangeAndInvert(float rawL0)
        {
            float pol = intifaceInvertL0 ? (1.0f - rawL0) : rawL0;
            float minR = Mathf.Clamp01(Mathf.Min(intifaceMinRange, intifaceMaxRange));
            float maxR = Mathf.Clamp01(Mathf.Max(intifaceMinRange, intifaceMaxRange));
            return Mathf.Lerp(minR, maxR, Mathf.Clamp01(pol));
        }

        private void ResetIntifaceInFlightState()
        {
            _intifaceStrokeInFlight = false;
            _intifaceStrokeRemainingWallSec = 0f;
            _intifaceLastKeyframeIndex = -1;
            _intifaceWasPlaying = false;
        }

        private void SyncIntifaceClientPriorityState()
        {
            if (intifaceClient == null)
                return;

            bool shouldPause = !enableIntifaceDirect || IsMfpPriorityActive;
            bool wasPaused = intifaceClient.IsPausedByExternalPriority;
            if (shouldPause && (!wasPaused || _intifaceWasPlaying || _intifaceStrokeInFlight || IsIntifaceDirectDriving))
            {
                ResetIntifaceInFlightState();
                IsIntifaceDirectDriving = false;
                intifaceClient.RequestStopAllDevices();
            }
            intifaceClient.IsPausedByExternalPriority = shouldPause;
            if (!shouldPause && Application.isPlaying && !intifaceClient.IsRunning)
                intifaceClient.StartClient();
        }

        /// <summary>
        /// Intiface Central direct Buttplug v3 L0 look-ahead transmission step (15..20Hz BLE-safe).
        /// Automatically bypassed whenever MultiFunPlayer is connected via OFS WebSocket or sending UDP TCode
        /// (strict double-send prevention guard).
        /// </summary>
        public void StepIntifaceDirectOutbound(float deltaTime)
        {
            StepIntifaceDirectInternal(
                deltaTime,
                _lastCycleTimeSec,
                _lastCycleDurationSec,
                _lastCycleSpeed,
                _lastCyclePlaying && motionOutputEnabled,
                stateJustChanged: false);
        }

        /// <summary>
        /// Deterministic entry point for automated verification (allows driving exact cycle phase/dt without PlayMode Animator).
        /// </summary>
        public bool StepIntifaceDirectForTest(
            float deltaTime,
            double cycleTimeSec,
            double cycleDurationSec,
            double effectiveSpeed,
            bool isPlaying,
            bool stateJustChanged = false)
        {
            return StepIntifaceDirectInternal(deltaTime, cycleTimeSec, cycleDurationSec, effectiveSpeed, isPlaying, stateJustChanged);
        }

        private bool StepIntifaceDirectInternal(
            float deltaTime,
            double cycleTimeSec,
            double cycleDurationSec,
            double effectiveSpeed,
            bool isPlaying,
            bool stateJustChanged)
        {
            SyncIntifaceClientPriorityState();

            // Hard double-send guard: NEVER transmit LinearCmd while MFP is connected or UDP-active
            if (!enableIntifaceDirect || IsMfpPriorityActive || intifaceClient == null ||
                !intifaceClient.IsHandshakeComplete || !intifaceClient.HasLinearDevice)
            {
                if (intifaceClient != null && (_intifaceWasPlaying || _intifaceStrokeInFlight || IsIntifaceDirectDriving))
                    intifaceClient.RequestStopAllDevices();
                ResetIntifaceInFlightState();
                IsIntifaceDirectDriving = false;
                return false;
            }

            if (stateJustChanged)
                BeginIntifaceMotionTransition();

            if (intifaceKeyframeDrivenMode)
                return StepIntifaceKeyframeDriven(deltaTime, cycleTimeSec, effectiveSpeed, isPlaying);

            return StepIntifaceFixedRateLookAhead(deltaTime, cycleTimeSec, effectiveSpeed, isPlaying);
        }

        /// <summary>
        /// Keyframe-driven Buttplug v3 LinearCmd dispatcher (default, ideal for The Handy FW4+ / Intiface Central).
        /// Sends ONE smooth hardware-interpolated LinearCmd per Funscript turnaround segment (e.g. 1500ms on Lap M2)
        /// eliminating 60ms BLE micro-stepping/chatter, while automatically decimating dense curves (>= 20Hz) to
        /// intifaceSendIntervalSec and reacting cleanly to live BPM/range/invert changes, motion switches, and pause.
        /// </summary>
        private bool StepIntifaceKeyframeDriven(
            float deltaTime,
            double cycleTimeSec,
            double effectiveSpeed,
            bool isPlaying)
        {
            float dt = Mathf.Max(0f, deltaTime);
            float sendInterval = Mathf.Clamp(intifaceSendIntervalSec, 0.05f, 0.10f);
            _intifaceTimeSinceLastSendSec += dt;

            float minR = Mathf.Clamp01(Mathf.Min(intifaceMinRange, intifaceMaxRange));
            float maxR = Mathf.Clamp01(Mathf.Max(intifaceMinRange, intifaceMaxRange));

            // Keep internal loopback LastIntifaceL0 continuously smooth every frame even between sparse hardware strokes
            float liveRaw01 = 0.5f;
            bool hasLiveWave = isPlaying && webSocketServer != null && webSocketServer.HasActivePack &&
                               webSocketServer.TrySampleNormalizedCycleL0(cycleTimeSec, out liveRaw01, out double liveDur) &&
                               liveDur > 1e-6;
            if (hasLiveWave)
            {
                float liveMapped01 = ApplyIntifaceRangeAndInvert(liveRaw01);
                if (_intifaceTransitionActive)
                {
                    _intifaceTransitionElapsedSec += dt;
                    float fadeDur = Mathf.Max(0.05f, _intifaceTransitionDurationSec);
                    float u = Mathf.Clamp01(_intifaceTransitionElapsedSec / fadeDur);
                    float smoothU = u * u * (3f - 2f * u);
                    LastIntifaceL0 = Mathf.Lerp(_intifaceTransitionStartPos01, liveMapped01, smoothU);
                    if (u >= 1f)
                        _intifaceTransitionActive = false;
                }
                else
                {
                    LastIntifaceL0 = liveMapped01;
                }
            }

            // Stopped / Paused: immediately halt any in-flight hardware LinearCmd via StopAllDevices, then zero BLE traffic
            if (!isPlaying)
            {
                if (_intifaceWasPlaying || _intifaceStrokeInFlight)
                {
                    ResetIntifaceInFlightState();
                    intifaceClient.RequestStopAllDevices();
                }
                if (_hasSentIntifaceOnce)
                    IsIntifaceDirectDriving = true;
                return false;
            }

            if (webSocketServer == null || !webSocketServer.HasActivePack)
            {
                ResetIntifaceInFlightState();
                return false;
            }

            if (_intifaceStrokeInFlight)
                _intifaceStrokeRemainingWallSec -= dt;

            double v = Math.Max(0.01, effectiveSpeed);
            bool justResumed = !_intifaceWasPlaying;
            bool speedChanged = _intifaceLastDispatchedSpeed > 0.0 &&
                                Math.Abs(v - _intifaceLastDispatchedSpeed) / Math.Max(0.01, _intifaceLastDispatchedSpeed) > 0.05;
            bool rangeChanged = _hasSentIntifaceOnce &&
                                (Mathf.Abs(minR - _intifaceLastDispatchedMinRange) > 0.005f ||
                                 Mathf.Abs(maxR - _intifaceLastDispatchedMaxRange) > 0.005f ||
                                 intifaceInvertL0 != _intifaceLastDispatchedInvert);
            bool strokeFinished = !_intifaceStrokeInFlight || _intifaceStrokeRemainingWallSec <= 0.005f;
            bool rateReady = _intifaceTimeSinceLastSendSec + 1e-4f >= sendInterval;

            bool shouldDispatch =
                strokeFinished ||
                justResumed ||
                _intifaceNeedsSmoothEntry ||
                ((speedChanged || rangeChanged) && rateReady);

            if (!shouldDispatch)
            {
                _intifaceWasPlaying = true;
                if (_hasSentIntifaceOnce)
                    IsIntifaceDirectDriving = true;
                return false;
            }

            // Enforce BLE ceiling even on rapid consecutive re-triggers
            if (_hasSentIntifaceOnce && !rateReady && !justResumed && !_intifaceNeedsSmoothEntry)
            {
                _intifaceWasPlaying = true;
                return false;
            }

            double minDeltaCycle = (double)sendInterval * v;
            int excludeIdx = (strokeFinished && !justResumed && !_intifaceNeedsSmoothEntry && !speedChanged && !rangeChanged)
                ? _intifaceLastKeyframeIndex
                : -1;

            if (!webSocketServer.TryGetNextNormalizedL0Keyframe(
                    cycleTimeSec,
                    minDeltaCycle,
                    excludeIdx,
                    out double deltaCycleSec,
                    out float rawTarget01,
                    out int kfIdx,
                    out int uniqueKfCount))
            {
                ResetIntifaceInFlightState();
                return false;
            }

            float targetPos01 = ApplyIntifaceRangeAndInvert(rawTarget01);
            double wallDurSec = deltaCycleSec / v;

            // Guard against stalling at the same extremum (e.g. TOP -> TOP) on multi-keyframe strokes if a frame hitch landed just past a turnaround
            if (uniqueKfCount >= 2 && _hasSentIntifaceOnce && !_intifaceNeedsSmoothEntry &&
                Mathf.Abs(targetPos01 - _lastIntifaceSentPos01) < 0.005f &&
                wallDurSec < 0.25 &&
                webSocketServer.TryGetNextNormalizedL0Keyframe(
                    cycleTimeSec,
                    minDeltaCycle,
                    kfIdx,
                    out double altDeltaCycleSec,
                    out float altRawTarget01,
                    out int altKfIdx,
                    out _))
            {
                float altPos01 = ApplyIntifaceRangeAndInvert(altRawTarget01);
                if (Mathf.Abs(altPos01 - _lastIntifaceSentPos01) >= 0.005f)
                {
                    targetPos01 = altPos01;
                    deltaCycleSec = altDeltaCycleSec;
                    wallDurSec = deltaCycleSec / v;
                    kfIdx = altKfIdx;
                }
            }

            // Pure 1-command-per-turnaround stroke (ZERO intermediate subdivision / micro-stepping on The Handy FW4+!).
            // Cap only ultra-slow segments (> 4.5s, e.g. BPM < 10) so Handy HDSP duration never exceeds 5000ms.
            if (wallDurSec > 4.5 && webSocketServer.TrySampleNormalizedCycleL0(cycleTimeSec + 2.0 * v, out float midRaw01, out _))
            {
                targetPos01 = ApplyIntifaceRangeAndInvert(midRaw01);
                wallDurSec = 2.0;
                kfIdx = -1;
            }

            // Smooth entry glide on motion switch (or initial connect) if the next turnaround would jump abruptly (>15% stroke faster than fadeDur)
            if (_intifaceNeedsSmoothEntry || !_hasSentIntifaceOnce)
            {
                float startPos01 = _hasSentIntifaceOnce ? _intifaceTransitionStartPos01 : 0.5f;
                float fadeDur = Mathf.Max(0.05f, intifaceTransitionFadeSec);
                if (Mathf.Abs(targetPos01 - startPos01) > 0.15f && wallDurSec < fadeDur)
                {
                    if (webSocketServer.TrySampleNormalizedCycleL0(cycleTimeSec + fadeDur * v, out float entryRaw01, out _))
                    {
                        targetPos01 = ApplyIntifaceRangeAndInvert(entryRaw01);
                        wallDurSec = fadeDur;
                        kfIdx = -1;
                    }
                    else
                    {
                        wallDurSec = fadeDur;
                    }
                }
                _intifaceTransitionDurationSec = Mathf.Clamp((float)wallDurSec, 0.05f, fadeDur);
                _intifaceTransitionTargetPos01 = targetPos01;
                _intifaceNeedsSmoothEntry = false;
            }

            int durationMs = Mathf.Clamp(Mathf.RoundToInt((float)(wallDurSec * 1000.0)), Mathf.RoundToInt(sendInterval * 1000f), 5000);

            // Avoid redundant BLE packets on constant-hold L0 packs
            if (uniqueKfCount <= 1 && _hasSentIntifaceOnce && Mathf.Abs(targetPos01 - _lastIntifaceSentPos01) < 0.003f)
            {
                _intifaceStrokeInFlight = true;
                _intifaceStrokeRemainingWallSec = durationMs * 0.001f;
                _intifaceLastKeyframeIndex = kfIdx;
                _intifaceWasPlaying = true;
                IsIntifaceDirectDriving = true;
                return false;
            }

            bool sent = intifaceClient.TrySendLinearCmd(targetPos01, durationMs);
            if (sent)
            {
                _lastIntifaceSentPos01 = targetPos01;
                _hasSentIntifaceOnce = true;
                _intifaceStrokeInFlight = true;
                _intifaceStrokeRemainingWallSec = durationMs * 0.001f;
                _intifaceLastKeyframeIndex = kfIdx;
                _intifaceLastDispatchedSpeed = v;
                _intifaceLastDispatchedMinRange = minR;
                _intifaceLastDispatchedMaxRange = maxR;
                _intifaceLastDispatchedInvert = intifaceInvertL0;
                _intifaceTimeSinceLastSendSec = 0f;
                _intifaceWasPlaying = true;
                if (!hasLiveWave)
                    LastIntifaceL0 = targetPos01;
                IsIntifaceDirectDriving = true;
            }
            return sent;
        }

        private bool StepIntifaceFixedRateLookAhead(
            float deltaTime,
            double cycleTimeSec,
            double effectiveSpeed,
            bool isPlaying)
        {
            float dt = Mathf.Max(0f, deltaTime);
            float sendInterval = Mathf.Clamp(intifaceSendIntervalSec, 0.05f, 0.10f);
            _intifaceSendAccumSec += dt;
            if (_intifaceSendAccumSec + 1e-4f < sendInterval)
                return false;

            // Keep cadence steady without multi-command burst catch-up on frame hitches
            _intifaceSendAccumSec = Mathf.Max(0f, _intifaceSendAccumSec - sendInterval);
            if (_intifaceSendAccumSec >= sendInterval)
                _intifaceSendAccumSec = 0f;

            float rawL0 = _hasSentIntifaceOnce ? _lastIntifaceSentPos01 : 0.5f;
            bool sampledActiveWave = false;
            if (isPlaying && webSocketServer != null && webSocketServer.HasActivePack)
            {
                double v = Math.Max(0.0, effectiveSpeed);
                double lookAheadTimeSec = cycleTimeSec + (double)sendInterval * v;
                if (webSocketServer.TrySampleNormalizedCycleL0(lookAheadTimeSec, out float sampled01, out double cachedCycleDur) &&
                    cachedCycleDur > 1e-6)
                {
                    rawL0 = sampled01;
                    sampledActiveWave = true;
                }
            }
            else if (!isPlaying && _hasSentIntifaceOnce)
            {
                // Stopped: hold exact previous output (will be suppressed by < 0.003f check below)
                rawL0 = _lastIntifaceSentPos01;
            }
            else
            {
                rawL0 = 0.5f;
            }

            float targetPos01 = (sampledActiveWave || !_hasSentIntifaceOnce)
                ? ApplyIntifaceRangeAndInvert(rawL0)
                : _lastIntifaceSentPos01;

            // Smooth crossfade (~0.35s) immediately after motion switch to prevent sudden physical jumps
            float finalPos01 = targetPos01;
            if (_intifaceTransitionActive)
            {
                _intifaceTransitionElapsedSec += sendInterval;
                float fadeDur = Mathf.Max(0.05f, intifaceTransitionFadeSec);
                float u = Mathf.Clamp01(_intifaceTransitionElapsedSec / fadeDur);
                float smoothU = u * u * (3f - 2f * u);
                finalPos01 = Mathf.Lerp(_intifaceTransitionStartPos01, targetPos01, smoothU);
                if (u >= 1f)
                    _intifaceTransitionActive = false;
            }

            // Stopped / Paused: immediately send StopAllDevices on play->pause edge, then zero BLE traffic
            if (!isPlaying)
            {
                if (_intifaceWasPlaying)
                {
                    _intifaceWasPlaying = false;
                    intifaceClient.RequestStopAllDevices();
                }
                if (_hasSentIntifaceOnce)
                {
                    LastIntifaceL0 = _lastIntifaceSentPos01;
                    IsIntifaceDirectDriving = true;
                }
                return false;
            }

            int durationMs = Mathf.Clamp(Mathf.RoundToInt(sendInterval * 1000f), 20, 500);
            bool sent = intifaceClient.TrySendLinearCmd(finalPos01, durationMs);
            if (sent)
            {
                _lastIntifaceSentPos01 = finalPos01;
                _hasSentIntifaceOnce = true;
                _intifaceWasPlaying = true;
                LastIntifaceL0 = finalPos01;
                IsIntifaceDirectDriving = true;
            }
            return sent;
        }

        /// <summary>
        /// Inbound device -> Unity application and smooth fallback step (called in LateUpdate).
        /// Priority:
        ///   1. MFP UDP TCode receiving -> apply full 6-axis TCode values.
        ///   2. MFP disconnected &amp; Intiface direct LinearCmd driving -> internal loopback of range-clamped L0 (other axes neutral 0.5f).
        ///   3. Neither active -> smooth fallbackBlendDurationSec (0.2s) blend back to normal Unity animation.
        /// </summary>
        public void StepInboundApply(float deltaTime)
        {
            float dt = Mathf.Max(0f, deltaTime);
            bool mfpUdpReceiving = udpReceiver != null && udpReceiver.IsReceivingActive;
            bool intifaceLoopbackActive = !mfpUdpReceiving && !IsMfpPriorityActive && IsIntifaceDirectDriving;

            float blendDur = Mathf.Max(0.01f, fallbackBlendDurationSec);
            float targetWeight = (mfpUdpReceiving || intifaceLoopbackActive) ? 1f : 0f;
            float maxDelta = dt / blendDur;
            BlendWeight = Mathf.MoveTowards(BlendWeight, targetWeight, maxDelta);

            float l0, l1, l2, r0, r1, r2;
            if (mfpUdpReceiving)
            {
                l0 = udpReceiver.L0;
                l1 = udpReceiver.L1;
                l2 = udpReceiver.L2;
                r0 = udpReceiver.R0;
                r1 = udpReceiver.R1;
                r2 = udpReceiver.R2;
            }
            else if (intifaceLoopbackActive)
            {
                l0 = LastIntifaceL0;
                l1 = 0.5f;
                l2 = 0.5f;
                r0 = 0.5f;
                r1 = 0.5f;
                r2 = 0.5f;
            }
            else
            {
                l0 = udpReceiver != null ? udpReceiver.L0 : LastIntifaceL0;
                l1 = udpReceiver != null ? udpReceiver.L1 : 0.5f;
                l2 = udpReceiver != null ? udpReceiver.L2 : 0.5f;
                r0 = udpReceiver != null ? udpReceiver.R0 : 0.5f;
                r1 = udpReceiver != null ? udpReceiver.R1 : 0.5f;
                r2 = udpReceiver != null ? udpReceiver.R2 : 0.5f;
            }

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
        /// <summary>
        /// Normalizes each clip's virtual OFS loop duration to 1.0s per stroke cycle (60 BPM = speed 1.0)
        /// so ALL motions stream at identical mfpSpeed = CurrentBpm / 60.0 (e.g., 1.1667 at 70 BPM, <= 2.333
        /// even at 140 BPM — never exceeding OFS's 3.0x speed limit and never changing speed across switches!).
        /// </summary>
        private double ResolveNormalizedVirtualLoopDuration(double rawClipDurationSec)
        {
            if (settingsMenuController != null)
            {
                int cycles = settingsMenuController.ResolveCyclesForClipLength(
                    settingsMenuController.ActiveSceneIndex,
                    settingsMenuController.ActiveMotionSlotIndex,
                    (float)rawClipDurationSec);
                if (cycles >= 1)
                    return cycles * 1.0;
            }
            return Math.Max(0.001, rawClipDurationSec);
        }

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
            if (intifaceClient == null)
                intifaceClient = GetComponent<IntifaceButtplugClient>() ?? FindFirstObjectByType<IntifaceButtplugClient>(FindObjectsInactive.Include);
            if (intifaceClient == null && Application.isPlaying && enableIntifaceDirect)
                intifaceClient = gameObject.AddComponent<IntifaceButtplugClient>();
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
