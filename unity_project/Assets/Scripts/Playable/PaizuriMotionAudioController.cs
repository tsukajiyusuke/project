using System;
using System.Collections.Generic;
using UnityEngine;
using VRGame.SoftBody;
using VRGame.UI;

namespace VRProject.Playable
{
    /// <summary>
    /// Commercial OpenXR runtime SE driver for Paizuri motions (zero VRChat SDK dependency).
    /// Synchronizes GPZ A_Paizuri clips (in / out / smash / slide) to live cleavage/nipple insertion
    /// depth from GPZOpenXRContactBridge, with automatic BPM-cadence fallback for low-depth-span states,
    /// automatic In -> Smash switching at high BPM (>= smashBpmThreshold), and live Main x SE volume
    /// linkage to Tab 3 AdvancedSettingsController.
    /// </summary>
    [DefaultExecutionOrder(12700)]
    public class PaizuriMotionAudioController : MonoBehaviour
    {
        public enum SeSlot
        {
            None = 0,
            In = 1,
            Out = 2,
            Smash = 3,
            Slide = 4
        }

        public enum TriggerSourceMode
        {
            Idle = 0,
            PhysicalDepth = 1,
            BpmCadenceFallback = 2,
            PhysicalLateralTwist = 3
        }

        public enum MotionAudioMode
        {
            Standard = 0,
            OutOnly = 1,
            LateralTwist = 2
        }

        private const int OneShotPoolSize = 3;
        private const int DepthWindowCapacity = 128;
        private const float OnsetPeakRatioThreshold = 0.10f;
        private const float OnsetPreRollSec = 0.012f;
        private const float MinSkipOnsetSec = 0.025f;

        [Header("Scene References")]
        [SerializeField] private GPZOpenXRContactBridge gpzBridge;
        [SerializeField] private SoftBodyBreastController softBody;
        [SerializeField] private SettingsMenuController menuController;
        [SerializeField] private AdvancedSettingsController advancedSettings;
        [SerializeField] private SceneTransitionFader sceneFader;

        [Header("A_Paizuri Audio Clips (In / Out / Smash / Slide)")]
        [SerializeField] private AudioClip[] inClips = Array.Empty<AudioClip>();
        [SerializeField] private AudioClip[] outClips = Array.Empty<AudioClip>();
        [SerializeField] private AudioClip[] smashClips = Array.Empty<AudioClip>();
        [SerializeField] private AudioClip[] slideClips = Array.Empty<AudioClip>();

        [Header("A_Paizuri Mix & Pitch (Matches GPZ_SoundSet_A_Paizuri)")]
        [SerializeField] private Vector2 inVolumeRange = new Vector2(0.85f, 1.00f);
        [SerializeField] private Vector2 inPitchRange = new Vector2(0.95f, 1.08f);
        [SerializeField] private Vector2 outVolumeRange = new Vector2(0.55f, 0.75f);
        [SerializeField] private Vector2 outPitchRange = new Vector2(1.00f, 1.12f);
        [SerializeField] private Vector2 smashVolumeRange = new Vector2(1.00f, 1.00f);
        [SerializeField] private Vector2 smashPitchRange = new Vector2(0.90f, 1.00f);
        [Tooltip("Enable continuous slide_01/02 friction loop while stroking (disabled by default until speed-matched slide audio is tuned).")]
        [SerializeField] private bool enableSlideLoop = false;
        [Range(0f, 1f)] [SerializeField] private float slideBaseVolume = 0.70f;
        [Range(0.5f, 1.5f)] [SerializeField] private float slidePitch = 1.00f;

        [Header("Trigger & Envelope Tuning")]
        [Tooltip("At or above this BPM, deepest insertion peak plays Smash instead of In.")]
        [Range(60f, 140f)] [SerializeField] private float smashBpmThreshold = 100f;
        [Tooltip("Below this BPM, all stroke triggers and slide loop silence cleanly.")]
        [Range(0.1f, 5.0f)] [SerializeField] private float minActiveBpm = 1.0f;
        [Tooltip("Minimum live plug depth peak-to-peak span (meters) required for physical peak/valley triggering.")]
        [Range(0.001f, 0.020f)] [SerializeField] private float minPhysicalSpanMeters = 0.004f;
        [Tooltip("Time (sec) after motion start to allow physical depth span to establish before cadence fallback engages.")]
        [Range(0.15f, 1.50f)] [SerializeField] private float fallbackEngageDelaySec = 0.55f;
        [Range(0.02f, 0.50f)] [SerializeField] private float slideFadeInSec = 0.14f;
        [Range(0.02f, 0.60f)] [SerializeField] private float slideFadeOutSec = 0.20f;
        [Range(0.0f, 0.30f)] [SerializeField] private float motionSwitchGraceSec = 0.08f;

        [Header("3D Spatial Audio")]
        [Range(0f, 1f)] [SerializeField] private float spatialBlend = 0.65f;
        [Min(0.05f)] [SerializeField] private float minDistance = 0.35f;
        [Min(0.5f)] [SerializeField] private float maxDistance = 3.50f;

        private Transform _emitterAnchor;
        private AudioSource[] _oneShotPool;
        private float[] _oneShotBaseVolumes;
        private int _oneShotCursor;
        private AudioSource _slideSource;

        private bool _eventsBound;
        private bool _volumeEventsBound;

        // Live tracking state
        private bool _hasDepthSample;
        private float _depthSmooth;
        private float _prevDepthSmooth;
        private float _prevVel;
        private float _envMin;
        private float _envMax;
        private bool _armedForIn = true;
        private bool _armedForOut;
        private bool _lateralArmedRight = true;
        private bool _lateralArmedLeft = true;
        private bool _lateralArmedCenter;
        private float _prevLateralNorm = 0.5f;
        private float _timeSinceLastPeak = 10f;
        private float _timeSinceLastValley = 10f;
        private float _timeSinceMotionStart;
        private float _graceRemaining;
        private float _fallbackPhase01;
        private float _slideEnvelope01;

        // Sliding time-stamped depth window (prevents slow-BPM envelope collapse!)
        private float _simClockSec;
        private readonly float[] _winTimes = new float[DepthWindowCapacity];
        private readonly float[] _winDepths = new float[DepthWindowCapacity];
        private int _winHead;
        private int _winCount;
        private float _lastWinPushSec = -10f;

        // Cached leading-silence onset skip offsets per AudioClip (eliminates 450..1000ms dead silence in in_01..05.ogg)
        private readonly Dictionary<AudioClip, float> _clipStartOffsetCache = new Dictionary<AudioClip, float>(16);

        // Non-repeating clip shuffle memory
        private int _lastInIdx = -1;
        private int _lastOutIdx = -1;
        private int _lastSmashIdx = -1;
        private int _lastSlideIdx = -1;

        // Deterministic PRNG for audio variation (reproducible in tests, varied at runtime)
        private System.Random _rng = new System.Random(20261224);

        // Diagnostic & verification telemetry
        public float EffectiveSeVolume01 { get; private set; } =
            (AdvancedSettingsController.DefaultMainVolume / 100f) *
            (AdvancedSettingsController.DefaultSeVolume / 100f);
        public int InPlayCount { get; private set; }
        public int OutPlayCount { get; private set; }
        public int SmashPlayCount { get; private set; }
        public bool EnableSlideLoop => enableSlideLoop;
        public bool IsSlideActive => _slideEnvelope01 > 0.01f;
        public float SlideEnvelope01 => _slideEnvelope01;
        public float CurrentSlideOutputVolume => _slideSource != null ? _slideSource.volume : (_slideEnvelope01 * slideBaseVolume * EffectiveSeVolume01);
        public float LastDepthSpanMeters => _hasDepthSample ? Mathf.Max(0f, _envMax - _envMin) : 0f;
        public TriggerSourceMode LastTriggerMode { get; private set; } = TriggerSourceMode.Idle;
        public MotionAudioMode ActiveMotionAudioMode { get; private set; } = MotionAudioMode.Standard;
        public SeSlot LastPlayedSlot { get; private set; } = SeSlot.None;
        public string LastPlayedClipName { get; private set; } = string.Empty;
        public float LastInTriggerNorm { get; private set; } = -1f;
        public float LastOutTriggerNorm { get; private set; } = -1f;
        public float LastTriggerStartOffsetSec { get; private set; }
        public float SmashBpmThreshold => smashBpmThreshold;

        public int InClipCount => CountValidClips(inClips);
        public int OutClipCount => CountValidClips(outClips);
        public int SmashClipCount => CountValidClips(smashClips);
        public int SlideClipCount => CountValidClips(slideClips);
        public bool HasCompleteClipSet =>
            InClipCount == 5 && OutClipCount == 5 && SmashClipCount == 5 && SlideClipCount == 2;

        private void Awake()
        {
            ResolveReferencesIfNeeded();
            EnsureAudioSources();
            PrewarmClipOnsetCache();
            SyncVolumeFromAdvancedSettings();
            BindEvents();
        }

        private void OnEnable()
        {
            ResolveReferencesIfNeeded();
            EnsureAudioSources();
            PrewarmClipOnsetCache();
            SyncVolumeFromAdvancedSettings();
            BindEvents();
        }

        private void OnDisable()
        {
            UnbindEvents();
            StopAllAudioImmediate();
        }

        private void OnDestroy()
        {
            UnbindEvents();
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying)
                return;

            EvaluateStep(Time.deltaTime, allowAudioPlayback: true);
        }

        public void EditorBindReferences(
            GPZOpenXRContactBridge bridge,
            SoftBodyBreastController breastController,
            SettingsMenuController menu,
            AdvancedSettingsController advanced,
            SceneTransitionFader fader)
        {
            gpzBridge = bridge;
            softBody = breastController;
            menuController = menu;
            advancedSettings = advanced;
            sceneFader = fader;
        }

        public void EditorAssignClips(
            AudioClip[] inSet,
            AudioClip[] outSet,
            AudioClip[] smashSet,
            AudioClip[] slideSet)
        {
            inClips = inSet ?? Array.Empty<AudioClip>();
            outClips = outSet ?? Array.Empty<AudioClip>();
            smashClips = smashSet ?? Array.Empty<AudioClip>();
            slideClips = slideSet ?? Array.Empty<AudioClip>();
        }

        public void ResetDiagnosticsAndTracking(bool stopAudio = false)
        {
            InPlayCount = 0;
            OutPlayCount = 0;
            SmashPlayCount = 0;
            LastPlayedSlot = SeSlot.None;
            LastPlayedClipName = string.Empty;
            LastTriggerMode = TriggerSourceMode.Idle;
            LastInTriggerNorm = -1f;
            LastOutTriggerNorm = -1f;
            LastTriggerStartOffsetSec = 0f;

            ResetStrokeTracking(resetSlideEnvelope: stopAudio);
            if (stopAudio)
                StopAllAudioImmediate();
        }

        public void SetEffectiveSeVolume01(float gain01)
        {
            EffectiveSeVolume01 = Mathf.Clamp01(gain01);
            ApplyVolumeToActiveSources();
        }

        public void SetSlideLoopEnabled(bool enabled)
        {
            enableSlideLoop = enabled;
            if (!enableSlideLoop)
            {
                _slideEnvelope01 = 0f;
                if (_slideSource != null)
                {
                    _slideSource.volume = 0f;
                    _slideSource.Stop();
                }
            }
        }

        /// <summary>
        /// Advances audio phase tracking, peak/valley one-shot triggering, and slide-loop envelope by dt.
        /// Called automatically in PlayMode LateUpdate, and callable directly in EditMode diagnostic verification.
        /// </summary>
        public void EvaluateStep(float dt, bool allowAudioPlayback = true)
        {
            if (dt <= 1e-6f)
                return;

            ResolveReferencesIfNeeded();
            SyncVolumeFromAdvancedSettings();
            if (allowAudioPlayback)
                EnsureAudioSources();

            UpdateEmitterAnchorPosition();

            float bpm = menuController != null ? menuController.CurrentBpm : 0f;
            float motionSpeed = menuController != null ? menuController.CurrentMotionSpeed : 0f;
            bool isFading = sceneFader != null && sceneFader.CurrentAlpha > 0.15f;
            bool isMoving = bpm >= minActiveBpm && motionSpeed > 0.001f && !isFading;

            if (!isMoving)
            {
                LastTriggerMode = TriggerSourceMode.Idle;
                _graceRemaining = 0f;
                StepSlideEnvelope(targetActive: false, dt, allowAudioPlayback);
                return;
            }

            // Active stroking -> fade in slide loop only when enableSlideLoop is ON
            StepSlideEnvelope(targetActive: enableSlideLoop && EffectiveSeVolume01 > 0.0005f, dt, allowAudioPlayback);

            _timeSinceLastPeak += dt;
            _timeSinceLastValley += dt;
            _timeSinceMotionStart += dt;
            _simClockSec += dt;

            if (_graceRemaining > 0f)
            {
                _graceRemaining = Mathf.Max(0f, _graceRemaining - dt);
                SampleDepthWithoutTrigger(dt);
                return;
            }

            float strokePeriodSec = 60f / Mathf.Max(1f, bpm);
            bool useSmash = bpm >= smashBpmThreshold;
            MotionAudioMode audioMode = ResolveActiveMotionAudioMode();
            ActiveMotionAudioMode = audioMode;

            if (audioMode == MotionAudioMode.LateralTwist)
            {
                EvaluateLateralTwistStep(dt, bpm, strokePeriodSec, useSmash, allowAudioPlayback);
                return;
            }

            bool peakUsesOut = audioMode == MotionAudioMode.OutOnly;
            float minPeakToPeakSec = Mathf.Clamp(strokePeriodSec * 0.65f, 0.24f, 4.00f);
            float minHalfStrokeGapSec = Mathf.Clamp(strokePeriodSec * 0.22f, 0.09f, 1.20f);

            bool hasLiveDepth = TrySampleUnclampedInsertDepth(out float rawDepth);
            if (hasLiveDepth)
            {
                float windowSpanSec = Mathf.Clamp(strokePeriodSec * 1.45f, 0.90f, 6.0f);
                if (!_hasDepthSample)
                {
                    _hasDepthSample = true;
                    _depthSmooth = rawDepth;
                    _prevDepthSmooth = rawDepth;
                    _prevVel = 0f;
                    ClearDepthWindow();
                    PushDepthWindowSample(_simClockSec, rawDepth, windowSpanSec);
                    _envMin = rawDepth;
                    _envMax = rawDepth;
                }
                else
                {
                    float alpha = 1f - Mathf.Exp(-dt / 0.018f);
                    _prevDepthSmooth = _depthSmooth;
                    _depthSmooth = Mathf.Lerp(_depthSmooth, rawDepth, alpha);

                    // Sample into sliding time window (preserves true peak/valley across slow strokes without collapsing!)
                    float minSampleStep = Mathf.Max(0.015f, windowSpanSec / (DepthWindowCapacity - 8));
                    if (_simClockSec - _lastWinPushSec >= minSampleStep)
                        PushDepthWindowSample(_simClockSec, _depthSmooth, windowSpanSec);
                    ComputeDepthWindowMinMax(_simClockSec, windowSpanSec, _depthSmooth, out _envMin, out _envMax);
                }

                float span = _envMax - _envMin;
                if (span >= minPhysicalSpanMeters)
                {
                    LastTriggerMode = TriggerSourceMode.PhysicalDepth;
                    float norm = Mathf.Clamp01((_depthSmooth - _envMin) / span);
                    float vel = (_depthSmooth - _prevDepthSmooth) / Mathf.Max(dt, 1e-4f);
                    float velDeadband = Mathf.Max(0.0002f, (span / Mathf.Max(strokePeriodSec, 0.4f)) * 0.03f);

                    if (norm <= 0.40f) _armedForIn = true;
                    if (norm >= 0.60f) _armedForOut = true;

                    // Trigger strictly at the actual turnaround apex (zero-crossing of velocity), never mid-stroke!
                    bool peakTurn = _prevVel > velDeadband && vel <= velDeadband && norm >= 0.65f;
                    bool peakHold = norm >= 0.96f && Mathf.Abs(vel) <= velDeadband * 2.5f && _timeSinceLastPeak >= strokePeriodSec * 0.78f;
                    if (_armedForIn && (peakTurn || peakHold) &&
                        _timeSinceLastPeak >= minPeakToPeakSec &&
                        _timeSinceLastValley >= minHalfStrokeGapSec)
                    {
                        LastInTriggerNorm = norm;
                        if (peakUsesOut)
                            TriggerStrokeValley(allowAudioPlayback);
                        else
                            TriggerStrokePeak(useSmash, allowAudioPlayback);
                        _armedForIn = false;
                        _armedForOut = true;
                        _timeSinceLastPeak = 0f;
                        _fallbackPhase01 = 0.5f;
                    }
                    else
                    {
                        bool valleyTurn = _prevVel < -velDeadband && vel >= -velDeadband && norm <= 0.35f;
                        bool valleyHold = norm <= 0.04f && Mathf.Abs(vel) <= velDeadband * 2.5f && _timeSinceLastValley >= strokePeriodSec * 0.78f;
                        if (_armedForOut && (valleyTurn || valleyHold) &&
                            _timeSinceLastValley >= minPeakToPeakSec &&
                            _timeSinceLastPeak >= minHalfStrokeGapSec)
                        {
                            LastOutTriggerNorm = norm;
                            TriggerStrokeValley(allowAudioPlayback);
                            _armedForOut = false;
                            _armedForIn = true;
                            _timeSinceLastValley = 0f;
                            _fallbackPhase01 = 0.0f;
                        }
                    }

                    _prevVel = vel;
                    return;
                }
            }

            // Fallback to calibrated BPM cadence when physical plug is inactive or depth span stays < 4mm past 0.75 stroke
            float effectiveFallbackDelay = Mathf.Max(fallbackEngageDelaySec, strokePeriodSec * 0.75f);
            if (!hasLiveDepth || _timeSinceMotionStart >= effectiveFallbackDelay)
            {
                LastTriggerMode = TriggerSourceMode.BpmCadenceFallback;
                float prevPhase = _fallbackPhase01;
                _fallbackPhase01 += (bpm / 60f) * dt;

                if (prevPhase < 0.5f && _fallbackPhase01 >= 0.5f && _timeSinceLastPeak >= minPeakToPeakSec)
                {
                    if (peakUsesOut)
                        TriggerStrokeValley(allowAudioPlayback);
                    else
                        TriggerStrokePeak(useSmash, allowAudioPlayback);
                    _timeSinceLastPeak = 0f;
                }
                if (_fallbackPhase01 >= 1.0f)
                {
                    _fallbackPhase01 -= Mathf.Floor(_fallbackPhase01);
                    if (_timeSinceLastValley >= minPeakToPeakSec)
                    {
                        TriggerStrokeValley(allowAudioPlayback);
                        _timeSinceLastValley = 0f;
                    }
                }
            }
        }

        /// <summary>
        /// Evaluates Left <-> Right lateral twist motion (e.g. Scene_AllFours Motion 2):
        ///   - Right-to-Left / Left-to-Right turnaround apex -> In (or Smash at >= smashBpmThreshold)
        ///   - Passing through lateral center (norm crossing 0.5) -> Out
        /// </summary>
        private void EvaluateLateralTwistStep(float dt, float bpm, float strokePeriodSec, bool useSmash, bool allowAudioPlayback)
        {
            float minTurnGapSec = Mathf.Clamp(strokePeriodSec * 0.30f, 0.12f, 2.00f);
            float minCenterGapSec = Mathf.Clamp(strokePeriodSec * 0.30f, 0.12f, 2.00f);
            float minCrossAfterTurnSec = Mathf.Clamp(strokePeriodSec * 0.10f, 0.05f, 0.60f);

            bool hasLateral = TrySampleLateralCleavageOffset(out float rawLat);
            if (hasLateral)
            {
                float windowSpanSec = Mathf.Clamp(strokePeriodSec * 1.45f, 0.90f, 6.0f);
                if (!_hasDepthSample)
                {
                    _hasDepthSample = true;
                    _depthSmooth = rawLat;
                    _prevDepthSmooth = rawLat;
                    _prevVel = 0f;
                    _prevLateralNorm = 0.5f;
                    ClearDepthWindow();
                    PushDepthWindowSample(_simClockSec, rawLat, windowSpanSec);
                    _envMin = rawLat;
                    _envMax = rawLat;
                }
                else
                {
                    float alpha = 1f - Mathf.Exp(-dt / 0.018f);
                    _prevDepthSmooth = _depthSmooth;
                    _depthSmooth = Mathf.Lerp(_depthSmooth, rawLat, alpha);

                    float minSampleStep = Mathf.Max(0.015f, windowSpanSec / (DepthWindowCapacity - 8));
                    if (_simClockSec - _lastWinPushSec >= minSampleStep)
                        PushDepthWindowSample(_simClockSec, _depthSmooth, windowSpanSec);
                    ComputeDepthWindowMinMax(_simClockSec, windowSpanSec, _depthSmooth, out _envMin, out _envMax);
                }

                float span = _envMax - _envMin;
                if (span >= minPhysicalSpanMeters)
                {
                    LastTriggerMode = TriggerSourceMode.PhysicalLateralTwist;
                    float norm = Mathf.Clamp01((_depthSmooth - _envMin) / span);
                    float vel = (_depthSmooth - _prevDepthSmooth) / Mathf.Max(dt, 1e-4f);
                    float velDeadband = Mathf.Max(0.0002f, (span / Mathf.Max(strokePeriodSec, 0.4f)) * 0.03f);

                    if (norm <= 0.45f) _lateralArmedRight = true;
                    if (norm >= 0.55f) _lateralArmedLeft = true;

                    bool rightTurn = _lateralArmedRight &&
                        ((_prevVel > velDeadband && vel <= velDeadband && norm >= 0.68f) ||
                         (norm >= 0.96f && Mathf.Abs(vel) <= velDeadband * 2.5f && _timeSinceLastPeak >= strokePeriodSec * 0.42f));
                    bool leftTurn = _lateralArmedLeft &&
                        ((_prevVel < -velDeadband && vel >= -velDeadband && norm <= 0.32f) ||
                         (norm <= 0.04f && Mathf.Abs(vel) <= velDeadband * 2.5f && _timeSinceLastPeak >= strokePeriodSec * 0.42f));

                    if ((rightTurn || leftTurn) && _timeSinceLastPeak >= minTurnGapSec)
                    {
                        LastInTriggerNorm = rightTurn ? norm : (1f - norm);
                        TriggerStrokePeak(useSmash, allowAudioPlayback);
                        if (rightTurn)
                        {
                            _lateralArmedRight = false;
                            _lateralArmedLeft = true;
                        }
                        else
                        {
                            _lateralArmedLeft = false;
                            _lateralArmedRight = true;
                        }
                        _lateralArmedCenter = true;
                        _timeSinceLastPeak = 0f;
                    }
                    else
                    {
                        bool crossedCenter =
                            (_prevLateralNorm > 0.5f && norm <= 0.5f) ||
                            (_prevLateralNorm < 0.5f && norm >= 0.5f);
                        if (_lateralArmedCenter && crossedCenter &&
                            _timeSinceLastValley >= minCenterGapSec &&
                            _timeSinceLastPeak >= minCrossAfterTurnSec)
                        {
                            LastOutTriggerNorm = norm;
                            TriggerStrokeValley(allowAudioPlayback);
                            _lateralArmedCenter = false;
                            _timeSinceLastValley = 0f;
                        }
                    }

                    _prevLateralNorm = norm;
                    _prevVel = vel;
                    return;
                }
            }

            // Calibrated BPM fallback for lateral twist: turnarounds at 0.25/0.75, center crossings at 0.50/1.00
            float effectiveFallbackDelay = Mathf.Max(fallbackEngageDelaySec, strokePeriodSec * 0.75f);
            if (!hasLateral || _timeSinceMotionStart >= effectiveFallbackDelay)
            {
                LastTriggerMode = TriggerSourceMode.BpmCadenceFallback;
                float prevPhase = _fallbackPhase01;
                _fallbackPhase01 += (bpm / 60f) * dt;
                float wrapped = _fallbackPhase01 >= 1f ? _fallbackPhase01 - Mathf.Floor(_fallbackPhase01) : _fallbackPhase01;

                bool hitTurn = (prevPhase < 0.25f && _fallbackPhase01 >= 0.25f) || (prevPhase < 0.75f && _fallbackPhase01 >= 0.75f);
                bool hitCenter = (prevPhase < 0.50f && _fallbackPhase01 >= 0.50f) || _fallbackPhase01 >= 1.0f;
                if (hitTurn && _timeSinceLastPeak >= minTurnGapSec)
                {
                    TriggerStrokePeak(useSmash, allowAudioPlayback);
                    _timeSinceLastPeak = 0f;
                }
                else if (hitCenter && _timeSinceLastValley >= minCenterGapSec)
                {
                    TriggerStrokeValley(allowAudioPlayback);
                    _timeSinceLastValley = 0f;
                }
                _fallbackPhase01 = wrapped;
            }
        }

        public MotionAudioMode ResolveActiveMotionAudioMode()
        {
            if (menuController == null || menuController.Catalog == null || menuController.Catalog.scenes == null)
                return MotionAudioMode.Standard;

            int sIdx = menuController.ActiveSceneIndex;
            int mSlot = menuController.ActiveMotionSlotIndex;
            if (sIdx < 0 || sIdx >= menuController.Catalog.scenes.Length)
                return MotionAudioMode.Standard;

            var scene = menuController.Catalog.scenes[sIdx];
            if (scene == null)
                return MotionAudioMode.Standard;

            string sid = scene.sceneId ?? string.Empty;
            // 膝立ち モーション 3,4,5,6 (slots 2,3,4,5) -> OutOnly
            if (string.Equals(sid, "Scene_Kneel", StringComparison.Ordinal))
                return (mSlot >= 2 && mSlot <= 5) ? MotionAudioMode.OutOnly : MotionAudioMode.Standard;

            // 膝上 モーション 1,2,5 (slots 0,1,4) -> OutOnly
            if (string.Equals(sid, "Scene_Lap", StringComparison.Ordinal))
                return (mSlot == 0 || mSlot == 1 || mSlot == 4) ? MotionAudioMode.OutOnly : MotionAudioMode.Standard;

            // 四つん這い モーション 1 (slot 0 -> OutOnly) / モーション 2 (slot 1 -> LateralTwist)
            if (string.Equals(sid, "Scene_AllFours", StringComparison.Ordinal))
            {
                if (mSlot == 0) return MotionAudioMode.OutOnly;
                if (mSlot == 1) return MotionAudioMode.LateralTwist;
                return MotionAudioMode.Standard;
            }

            // 仰向け モーション 1 (slot 0 -> OutOnly)
            if (string.Equals(sid, "Scene_Supine", StringComparison.Ordinal))
                return mSlot == 0 ? MotionAudioMode.OutOnly : MotionAudioMode.Standard;

            return MotionAudioMode.Standard;
        }

        private bool TrySampleLateralCleavageOffset(out float lateralMeters)
        {
            lateralMeters = 0f;
            if (softBody == null || softBody.breastLeft == null || softBody.breastRight == null)
                return false;

            Vector3 cleavageMid = 0.5f * (softBody.breastLeft.position + softBody.breastRight.position);
            if (softBody.breastTipLeft != null && softBody.breastTipRight != null)
            {
                Vector3 tipMid = 0.5f * (softBody.breastTipLeft.position + softBody.breastTipRight.position);
                cleavageMid = Vector3.Lerp(cleavageMid, tipMid, 0.5f);
            }

            Vector3 origin = (gpzBridge != null && gpzBridge.worldPlugTransform != null && gpzBridge.worldPlugTransform.gameObject.activeInHierarchy)
                ? gpzBridge.worldPlugTransform.position
                : transform.position;
            Vector3 rightAxis = transform.right;
            if (rightAxis.sqrMagnitude < 1e-5f)
                rightAxis = Vector3.right;
            else
                rightAxis.Normalize();

            lateralMeters = Vector3.Dot(cleavageMid - origin, rightAxis);
            return true;
        }

        /// <summary>
        /// Computes unclamped cleavage-to-plug insertion depth along the live GPZ plug axis so motions
        /// whose plug stays deeply embedded (saturating GPZ_Dent's 13.5cm clamp) still yield exact
        /// millimeter-accurate reciprocation phase.
        /// </summary>
        private bool TrySampleUnclampedInsertDepth(out float insertDepthMeters)
        {
            insertDepthMeters = 0f;
            if (gpzBridge == null)
                return false;

            Transform plugT = gpzBridge.worldPlugTransform;
            if (plugT != null && plugT.gameObject.activeInHierarchy &&
                softBody != null && softBody.breastLeft != null && softBody.breastRight != null)
            {
                Vector3 cleavageMid = 0.5f * (softBody.breastLeft.position + softBody.breastRight.position);
                if (softBody.breastTipLeft != null && softBody.breastTipRight != null)
                {
                    Vector3 tipMid = 0.5f * (softBody.breastTipLeft.position + softBody.breastTipRight.position);
                    cleavageMid = Vector3.Lerp(cleavageMid, tipMid, 0.5f);
                }

                Vector3 plugBase = plugT.position;
                Vector3 plugAxis = plugT.forward;
                float axisMag = plugAxis.magnitude;
                if (axisMag > 1e-5f)
                {
                    plugAxis /= axisMag;
                    // Positive = breasts moving toward plug root (deeper insertion -> In/Smash)
                    // Negative = breasts pulling back toward plug tip (withdrawal -> Out)
                    insertDepthMeters = gpzBridge.plugLengthMeters - Vector3.Dot(cleavageMid - plugBase, plugAxis);
                    return true;
                }
            }

            if (gpzBridge.LastDentActive)
            {
                insertDepthMeters = gpzBridge.LastDentDepthMeters;
                return true;
            }

            return false;
        }

        private void SampleDepthWithoutTrigger(float dt)
        {
            // Keep tracking clean after transition settle: do NOT lock _envMin/_envMax during motion switch grace
            // so initial pose jump cannot pollute the steady-state oscillation envelope.
            if (!TrySampleUnclampedInsertDepth(out float rawDepth))
                return;

            _depthSmooth = rawDepth;
            _prevDepthSmooth = rawDepth;
            _prevVel = 0f;
            _hasDepthSample = false;
        }

        private void TriggerStrokePeak(bool useSmash, bool allowAudioPlayback)
        {
            if (useSmash)
            {
                AudioClip clip = PickNonRepeatingClip(smashClips, ref _lastSmashIdx);
                SmashPlayCount++;
                LastPlayedSlot = SeSlot.Smash;
                LastPlayedClipName = clip != null ? clip.name : string.Empty;
                LastTriggerStartOffsetSec = ResolveClipStartOffsetSec(clip);
                if (allowAudioPlayback)
                    PlayOneShotClip(clip, smashVolumeRange, smashPitchRange, LastTriggerStartOffsetSec);
            }
            else
            {
                AudioClip clip = PickNonRepeatingClip(inClips, ref _lastInIdx);
                InPlayCount++;
                LastPlayedSlot = SeSlot.In;
                LastPlayedClipName = clip != null ? clip.name : string.Empty;
                LastTriggerStartOffsetSec = ResolveClipStartOffsetSec(clip);
                if (allowAudioPlayback)
                    PlayOneShotClip(clip, inVolumeRange, inPitchRange, LastTriggerStartOffsetSec);
            }
        }

        private void TriggerStrokeValley(bool allowAudioPlayback)
        {
            AudioClip clip = PickNonRepeatingClip(outClips, ref _lastOutIdx);
            OutPlayCount++;
            LastPlayedSlot = SeSlot.Out;
            LastPlayedClipName = clip != null ? clip.name : string.Empty;
            LastTriggerStartOffsetSec = ResolveClipStartOffsetSec(clip);
            if (allowAudioPlayback)
                PlayOneShotClip(clip, outVolumeRange, outPitchRange, LastTriggerStartOffsetSec);
        }

        private void PlayOneShotClip(AudioClip clip, Vector2 volRange, Vector2 pitchRange, float startOffsetSec)
        {
            if (clip == null || EffectiveSeVolume01 <= 0.0005f || _oneShotPool == null || _oneShotPool.Length == 0)
                return;

            int voiceIdx = _oneShotCursor % _oneShotPool.Length;
            _oneShotCursor++;

            AudioSource src = _oneShotPool[voiceIdx];
            if (src == null)
                return;

            float baseVol = RandomRange(volRange.x, volRange.y);
            float pitch = RandomRange(pitchRange.x, pitchRange.y);
            _oneShotBaseVolumes[voiceIdx] = baseVol;

            src.Stop();
            src.clip = clip;
            src.pitch = pitch;
            src.volume = Mathf.Clamp01(baseVol * EffectiveSeVolume01);
            float safeStart = Mathf.Clamp(startOffsetSec, 0f, Mathf.Max(0f, clip.length - 0.05f));
            src.time = safeStart;
            if (Application.isPlaying)
                src.Play();
        }

        public float ResolveClipStartOffsetSec(AudioClip clip)
        {
            if (clip == null)
                return 0f;
            if (_clipStartOffsetCache.TryGetValue(clip, out float cached))
                return cached;

            float offset = ComputeLeadingSilenceOffsetSec(clip);
            _clipStartOffsetCache[clip] = offset;
            return offset;
        }

        private void PrewarmClipOnsetCache()
        {
            PrewarmPool(inClips);
            PrewarmPool(outClips);
            PrewarmPool(smashClips);
        }

        private void PrewarmPool(AudioClip[] pool)
        {
            if (pool == null) return;
            for (int i = 0; i < pool.Length; i++)
                if (pool[i] != null)
                    ResolveClipStartOffsetSec(pool[i]);
        }

        /// <summary>
        /// Scans decompressed AudioClip samples to detect dead leading silence (such as 450..1000ms
        /// in GPZ A_Paizuri in_01..05.ogg) and returns an exact seek offset with a 12ms pre-roll
        /// so the acoustic impact lands flush with the physical turnaround apex.
        /// </summary>
        private static float ComputeLeadingSilenceOffsetSec(AudioClip clip)
        {
            if (clip == null || clip.samples <= 0 || clip.channels <= 0 || clip.frequency <= 0)
                return 0f;

            if (clip.loadState == AudioDataLoadState.Unloaded)
                clip.LoadAudioData();
            if (clip.loadState != AudioDataLoadState.Loaded)
                return 0f;

            int totalSamples = clip.samples * clip.channels;
            float[] data = new float[totalSamples];
            if (!clip.GetData(data, 0))
                return 0f;

            float peak = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float a = Mathf.Abs(data[i]);
                if (a > peak) peak = a;
            }
            if (peak < 1e-4f)
                return 0f;

            float threshold = peak * OnsetPeakRatioThreshold;
            int firstIdx = -1;
            for (int i = 0; i < data.Length; i++)
            {
                if (Mathf.Abs(data[i]) >= threshold)
                {
                    firstIdx = i / clip.channels;
                    break;
                }
            }
            if (firstIdx <= 0)
                return 0f;

            float onsetSec = firstIdx / (float)clip.frequency;
            if (onsetSec < MinSkipOnsetSec)
                return 0f;

            return Mathf.Clamp(onsetSec - OnsetPreRollSec, 0f, Mathf.Max(0f, clip.length - 0.08f));
        }

        private void ClearDepthWindow()
        {
            _winHead = 0;
            _winCount = 0;
            _lastWinPushSec = -10f;
        }

        private void PushDepthWindowSample(float timeSec, float depth, float windowSpanSec)
        {
            _winTimes[_winHead] = timeSec;
            _winDepths[_winHead] = depth;
            _winHead = (_winHead + 1) % DepthWindowCapacity;
            if (_winCount < DepthWindowCapacity) _winCount++;
            _lastWinPushSec = timeSec;
        }

        private void ComputeDepthWindowMinMax(float nowSec, float windowSpanSec, float curDepth, out float minVal, out float maxVal)
        {
            minVal = curDepth;
            maxVal = curDepth;
            float cutoff = nowSec - windowSpanSec;
            for (int i = 0; i < _winCount; i++)
            {
                int idx = (_winHead - 1 - i + DepthWindowCapacity) % DepthWindowCapacity;
                if (_winTimes[idx] < cutoff)
                    break;
                float d = _winDepths[idx];
                if (d < minVal) minVal = d;
                if (d > maxVal) maxVal = d;
            }
        }

        private void StepSlideEnvelope(bool targetActive, float dt, bool allowAudioPlayback)
        {
            float target = targetActive ? 1f : 0f;
            float dur = target > _slideEnvelope01 ? Mathf.Max(0.01f, slideFadeInSec) : Mathf.Max(0.01f, slideFadeOutSec);
            _slideEnvelope01 = Mathf.MoveTowards(_slideEnvelope01, target, dt / dur);

            if (!allowAudioPlayback || _slideSource == null)
                return;

            float outVol = Mathf.Clamp01(_slideEnvelope01 * slideBaseVolume * EffectiveSeVolume01);
            _slideSource.volume = outVol;
            _slideSource.pitch = slidePitch;

            if (targetActive && Application.isPlaying)
            {
                if (!_slideSource.isPlaying)
                {
                    AudioClip clip = PickNonRepeatingClip(slideClips, ref _lastSlideIdx);
                    if (clip != null)
                    {
                        _slideSource.clip = clip;
                        _slideSource.loop = true;
                        float startOffset = clip.length > 1.0f ? RandomRange(0f, clip.length * 0.75f) : 0f;
                        _slideSource.time = Mathf.Clamp(startOffset, 0f, Mathf.Max(0f, clip.length - 0.1f));
                        _slideSource.Play();
                    }
                }
            }
            else if (_slideEnvelope01 <= 0.0005f && _slideSource.isPlaying)
            {
                _slideSource.Stop();
            }
        }

        private void ApplyVolumeToActiveSources()
        {
            if (_slideSource != null)
                _slideSource.volume = Mathf.Clamp01(_slideEnvelope01 * slideBaseVolume * EffectiveSeVolume01);

            if (_oneShotPool != null && _oneShotBaseVolumes != null)
            {
                for (int i = 0; i < _oneShotPool.Length; i++)
                {
                    if (_oneShotPool[i] != null && _oneShotPool[i].isPlaying)
                        _oneShotPool[i].volume = Mathf.Clamp01(_oneShotBaseVolumes[i] * EffectiveSeVolume01);
                }
            }
        }

        private void StopAllAudioImmediate()
        {
            _slideEnvelope01 = 0f;
            if (_slideSource != null)
            {
                _slideSource.volume = 0f;
                _slideSource.Stop();
            }
            if (_oneShotPool != null)
            {
                for (int i = 0; i < _oneShotPool.Length; i++)
                {
                    if (_oneShotPool[i] != null)
                        _oneShotPool[i].Stop();
                }
            }
        }

        private void ResetStrokeTracking(bool resetSlideEnvelope)
        {
            _hasDepthSample = false;
            _depthSmooth = 0f;
            _prevDepthSmooth = 0f;
            _prevVel = 0f;
            _envMin = 0f;
            _envMax = 0f;
            ClearDepthWindow();
            _armedForIn = true;
            _armedForOut = false;
            _lateralArmedRight = true;
            _lateralArmedLeft = true;
            _lateralArmedCenter = false;
            _prevLateralNorm = 0.5f;
            _timeSinceLastPeak = 10f;
            _timeSinceLastValley = 10f;
            _timeSinceMotionStart = 0f;
            _graceRemaining = motionSwitchGraceSec;
            _fallbackPhase01 = 0f;
            if (resetSlideEnvelope)
            {
                _slideEnvelope01 = 0f;
                if (_slideSource != null && _slideSource.isPlaying)
                    _slideSource.Stop();
            }
        }

        private void UpdateEmitterAnchorPosition()
        {
            if (_emitterAnchor == null)
                return;

            if (gpzBridge != null && gpzBridge.worldPlugTransform != null && gpzBridge.worldPlugTransform.gameObject.activeInHierarchy)
            {
                Vector3 basePos = gpzBridge.worldPlugTransform.position;
                Vector3 forward = gpzBridge.worldPlugTransform.forward;
                _emitterAnchor.position = basePos + forward * (gpzBridge.plugLengthMeters * 0.5f);
                return;
            }

            if (softBody != null && softBody.breastLeft != null && softBody.breastRight != null)
            {
                _emitterAnchor.position = 0.5f * (softBody.breastLeft.position + softBody.breastRight.position);
                return;
            }

            _emitterAnchor.position = transform.position + Vector3.up * 0.9f;
        }

        private void EnsureAudioSources()
        {
            if (_emitterAnchor == null)
            {
                Transform existing = transform.Find("PaizuriAudioAnchor");
                if (existing != null)
                {
                    _emitterAnchor = existing;
                }
                else
                {
                    var go = new GameObject("PaizuriAudioAnchor");
                    go.transform.SetParent(transform, worldPositionStays: false);
                    _emitterAnchor = go.transform;
                }
            }

            if (_oneShotPool == null || _oneShotPool.Length != OneShotPoolSize)
            {
                _oneShotPool = new AudioSource[OneShotPoolSize];
                _oneShotBaseVolumes = new float[OneShotPoolSize];
                AudioSource[] existingSources = _emitterAnchor.GetComponents<AudioSource>();
                int reuse = 0;
                for (int i = 0; i < OneShotPoolSize; i++)
                {
                    AudioSource src = reuse < existingSources.Length
                        ? existingSources[reuse++]
                        : _emitterAnchor.gameObject.AddComponent<AudioSource>();
                    ConfigureAudioSource(src, loop: false);
                    _oneShotPool[i] = src;
                }

                _slideSource = reuse < existingSources.Length
                    ? existingSources[reuse]
                    : _emitterAnchor.gameObject.AddComponent<AudioSource>();
                ConfigureAudioSource(_slideSource, loop: true);
            }
            else if (_slideSource == null)
            {
                _slideSource = _emitterAnchor.gameObject.AddComponent<AudioSource>();
                ConfigureAudioSource(_slideSource, loop: true);
            }
        }

        private void ConfigureAudioSource(AudioSource src, bool loop)
        {
            src.playOnAwake = false;
            src.loop = loop;
            src.spatialBlend = spatialBlend;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = minDistance;
            src.maxDistance = maxDistance;
            src.dopplerLevel = 0f;
            src.volume = 0f;
        }

        private void ResolveReferencesIfNeeded()
        {
            if (gpzBridge == null)
                gpzBridge = GetComponent<GPZOpenXRContactBridge>() ?? GetComponentInChildren<GPZOpenXRContactBridge>(true);
            if (softBody == null)
                softBody = GetComponent<SoftBodyBreastController>() ?? GetComponentInChildren<SoftBodyBreastController>(true);
            if (menuController == null)
                menuController = FindFirstObjectByType<SettingsMenuController>(FindObjectsInactive.Include);
            if (advancedSettings == null)
                advancedSettings = menuController != null
                    ? menuController.AdvancedSettings ?? menuController.GetComponent<AdvancedSettingsController>()
                    : FindFirstObjectByType<AdvancedSettingsController>(FindObjectsInactive.Include);
            if (sceneFader == null)
                sceneFader = menuController != null && menuController.SceneFader != null
                    ? menuController.SceneFader
                    : FindFirstObjectByType<SceneTransitionFader>(FindObjectsInactive.Include);
        }

        private void BindEvents()
        {
            if (!_eventsBound && menuController != null)
            {
                menuController.OnSceneChanged += HandleSceneChanged;
                menuController.OnMotionChanged += HandleMotionChanged;
                _eventsBound = true;
            }

            if (!_volumeEventsBound && advancedSettings != null)
            {
                advancedSettings.OnEffectiveSeVolumeChanged += HandleEffectiveSeVolumeChanged;
                _volumeEventsBound = true;
            }
        }

        private void UnbindEvents()
        {
            if (_eventsBound && menuController != null)
            {
                menuController.OnSceneChanged -= HandleSceneChanged;
                menuController.OnMotionChanged -= HandleMotionChanged;
            }
            _eventsBound = false;

            if (_volumeEventsBound && advancedSettings != null)
                advancedSettings.OnEffectiveSeVolumeChanged -= HandleEffectiveSeVolumeChanged;
            _volumeEventsBound = false;
        }

        private void SyncVolumeFromAdvancedSettings()
        {
            if (advancedSettings != null)
            {
                float target = advancedSettings.EffectiveSeVolume01;
                if (Mathf.Abs(EffectiveSeVolume01 - target) > 1e-4f)
                {
                    EffectiveSeVolume01 = target;
                    ApplyVolumeToActiveSources();
                }
            }
        }

        private void HandleSceneChanged(int sceneIdx, SettingsUiSceneCatalog.SceneEntry scene)
        {
            ResetStrokeTracking(resetSlideEnvelope: true);
        }

        private void HandleMotionChanged(int slotIdx, SettingsUiSceneCatalog.MotionEntry motion)
        {
            ResetStrokeTracking(resetSlideEnvelope: false);
        }

        private void HandleEffectiveSeVolumeChanged(float gain01)
        {
            SetEffectiveSeVolume01(gain01);
        }

        private AudioClip PickNonRepeatingClip(AudioClip[] pool, ref int lastIdx)
        {
            if (pool == null || pool.Length == 0)
                return null;

            int validCount = 0;
            for (int i = 0; i < pool.Length; i++)
                if (pool[i] != null) validCount++;
            if (validCount == 0)
                return null;

            if (validCount == 1)
            {
                for (int i = 0; i < pool.Length; i++)
                {
                    if (pool[i] != null)
                    {
                        lastIdx = i;
                        return pool[i];
                    }
                }
            }

            for (int attempt = 0; attempt < 8; attempt++)
            {
                int idx = _rng.Next(0, pool.Length);
                if (pool[idx] != null && idx != lastIdx)
                {
                    lastIdx = idx;
                    return pool[idx];
                }
            }

            for (int i = 0; i < pool.Length; i++)
            {
                int idx = (Mathf.Max(0, lastIdx) + 1 + i) % pool.Length;
                if (pool[idx] != null)
                {
                    lastIdx = idx;
                    return pool[idx];
                }
            }
            return null;
        }

        private float RandomRange(float min, float max)
        {
            if (max <= min) return min;
            return min + (float)_rng.NextDouble() * (max - min);
        }

        private static int CountValidClips(AudioClip[] clips)
        {
            if (clips == null) return 0;
            int n = 0;
            for (int i = 0; i < clips.Length; i++)
                if (clips[i] != null) n++;
            return n;
        }
    }
}
