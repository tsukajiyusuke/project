using System;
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
            BpmCadenceFallback = 2
        }

        private const int OneShotPoolSize = 3;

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
        private float _timeSinceLastPeak = 10f;
        private float _timeSinceLastValley = 10f;
        private float _timeSinceMotionStart;
        private float _graceRemaining;
        private float _fallbackPhase01;
        private float _slideEnvelope01;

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
        public SeSlot LastPlayedSlot { get; private set; } = SeSlot.None;
        public string LastPlayedClipName { get; private set; } = string.Empty;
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
            SyncVolumeFromAdvancedSettings();
            BindEvents();
        }

        private void OnEnable()
        {
            ResolveReferencesIfNeeded();
            EnsureAudioSources();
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

            if (_graceRemaining > 0f)
            {
                _graceRemaining = Mathf.Max(0f, _graceRemaining - dt);
                SampleDepthWithoutTrigger(dt);
                return;
            }

            float strokePeriodSec = 60f / Mathf.Max(1f, bpm);
            float minPeakToPeakSec = Mathf.Clamp(strokePeriodSec * 0.65f, 0.24f, 1.50f);
            float minHalfStrokeGapSec = Mathf.Clamp(strokePeriodSec * 0.22f, 0.09f, 0.45f);
            bool useSmash = bpm >= smashBpmThreshold;

            bool hasLiveDepth = TrySampleUnclampedInsertDepth(out float rawDepth);
            if (hasLiveDepth)
            {
                if (!_hasDepthSample)
                {
                    _hasDepthSample = true;
                    _depthSmooth = rawDepth;
                    _prevDepthSmooth = rawDepth;
                    _prevVel = 0f;
                    _envMin = rawDepth;
                    _envMax = rawDepth;
                }
                else
                {
                    float alpha = 1f - Mathf.Exp(-dt / 0.018f);
                    _prevDepthSmooth = _depthSmooth;
                    _depthSmooth = Mathf.Lerp(_depthSmooth, rawDepth, alpha);

                    // Fast adaptive envelope (~1.1 stroke periods) so motion switches never trap norm in stale bounds
                    float relaxRate = Mathf.Clamp01(dt / Mathf.Max(0.45f, strokePeriodSec * 1.15f));
                    if (_depthSmooth < _envMin) _envMin = _depthSmooth;
                    else _envMin = Mathf.Lerp(_envMin, _depthSmooth, relaxRate);

                    if (_depthSmooth > _envMax) _envMax = _depthSmooth;
                    else _envMax = Mathf.Lerp(_envMax, _depthSmooth, relaxRate);
                }

                float span = _envMax - _envMin;
                if (span >= minPhysicalSpanMeters)
                {
                    LastTriggerMode = TriggerSourceMode.PhysicalDepth;
                    float norm = Mathf.Clamp01((_depthSmooth - _envMin) / span);
                    float vel = (_depthSmooth - _prevDepthSmooth) / Mathf.Max(dt, 1e-4f);

                    if (norm <= 0.42f) _armedForIn = true;
                    if (norm >= 0.58f) _armedForOut = true;

                    bool peakTurn = _prevVel > 0.0005f && vel <= 0.0005f && norm >= 0.62f;
                    bool peakPlateau = norm >= 0.92f && _timeSinceLastPeak >= strokePeriodSec * 0.72f;
                    if (_armedForIn && (peakTurn || peakPlateau) &&
                        _timeSinceLastPeak >= minPeakToPeakSec &&
                        _timeSinceLastValley >= minHalfStrokeGapSec)
                    {
                        TriggerStrokePeak(useSmash, allowAudioPlayback);
                        _armedForIn = false;
                        _armedForOut = true;
                        _timeSinceLastPeak = 0f;
                        _fallbackPhase01 = 0.5f;
                    }
                    else
                    {
                        bool valleyTurn = _prevVel < -0.0005f && vel >= -0.0005f && norm <= 0.38f;
                        bool valleyPlateau = norm <= 0.08f && _timeSinceLastValley >= strokePeriodSec * 0.72f;
                        if (_armedForOut && (valleyTurn || valleyPlateau) &&
                            _timeSinceLastValley >= minPeakToPeakSec &&
                            _timeSinceLastPeak >= minHalfStrokeGapSec)
                        {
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

            // Fallback to calibrated BPM cadence when physical plug is inactive or depth span < 4mm
            if (!hasLiveDepth || _timeSinceMotionStart >= fallbackEngageDelaySec)
            {
                LastTriggerMode = TriggerSourceMode.BpmCadenceFallback;
                float prevPhase = _fallbackPhase01;
                _fallbackPhase01 += (bpm / 60f) * dt;

                if (prevPhase < 0.5f && _fallbackPhase01 >= 0.5f && _timeSinceLastPeak >= minPeakToPeakSec)
                {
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
                if (allowAudioPlayback)
                    PlayOneShotClip(clip, smashVolumeRange, smashPitchRange);
            }
            else
            {
                AudioClip clip = PickNonRepeatingClip(inClips, ref _lastInIdx);
                InPlayCount++;
                LastPlayedSlot = SeSlot.In;
                LastPlayedClipName = clip != null ? clip.name : string.Empty;
                if (allowAudioPlayback)
                    PlayOneShotClip(clip, inVolumeRange, inPitchRange);
            }
        }

        private void TriggerStrokeValley(bool allowAudioPlayback)
        {
            AudioClip clip = PickNonRepeatingClip(outClips, ref _lastOutIdx);
            OutPlayCount++;
            LastPlayedSlot = SeSlot.Out;
            LastPlayedClipName = clip != null ? clip.name : string.Empty;
            if (allowAudioPlayback)
                PlayOneShotClip(clip, outVolumeRange, outPitchRange);
        }

        private void PlayOneShotClip(AudioClip clip, Vector2 volRange, Vector2 pitchRange)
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
            if (Application.isPlaying)
                src.Play();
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
            _armedForIn = true;
            _armedForOut = false;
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
