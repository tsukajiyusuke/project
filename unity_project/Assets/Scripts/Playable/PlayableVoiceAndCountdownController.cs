using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using VRGame.Lipsync;
using VRGame.SoftBody;
using VRGame.UI;

namespace VRProject.Playable
{
    /// <summary>
    /// Playable scene voice, facial-expression event, GPZ_Cum SE, and 10-second Climax Countdown orchestrator.
    ///
    /// Rules:
    ///   - Normal / N_Normal: random non-repeating playback every 20..80s while motion is active
    ///     (suppressed during transitions, speaking, Cum SE, Climax/Outburst sequences, and 8s Continue wait).
    ///   - Change / Changed / N_Change:
    ///     * Manual motion select -> Normal scenes: VoiceCategory.Change; 膝立ち B (NSeries): VoiceCategory.N_Change.
    ///     * Auto-transition motion switch -> Normal scenes: VoiceCategory.Changed; 膝立ち B (NSeries): VoiceCategory.N_Change.
    ///   - Single-press (PC Left Click / VR Trigger):
    ///     * Locks all motion/scene transitions & BPM changes (manual + AutoTransition).
    ///     * Starts 10.0s red radial countdown HUD; starts Climax / N_Climax voice at (10 - clipDuration)s
    ///       so voice finishes right at countdown == 0.0s.
    ///     * At 0.0s: HUD disappears, plays random GPZ_Cum_01/02.ogg simultaneously with random Finish / N_Finish.
    ///     * After Cum SE finishes: slows to 30 BPM for 8.0s while waiting for Finish voice.
    ///     * When both Finish voice and 8.0s 30 BPM slowdown complete: unlocks controls and holds 0 BPM for 8.0s
    ///       (WaitingForContinue); after 8.0s restores pre-sequence BPM and plays random Continue (in Normal scenes).
    ///     * Re-triggering during the 8.0s WaitingForContinue pause preserves pre-sequence BPM and immediately
    ///       resumes it during the new 10.0s countdown.
    ///   - Double-press (PC Left Click x2 / VR Trigger x2 within doubleTapWindowSec):
    ///     * Locks all motion/scene transitions & BPM changes (manual + AutoTransition).
    ///     * Immediately plays random GPZ_Cum_01/02.ogg simultaneously with random Outburst / N_Outburst.
    ///     * After Cum SE finishes: slows to 30 BPM for 8.0s while waiting for Outburst voice, then unlocks
    ///       controls and enters the same 8.0s 0 BPM WaitingForContinue interval before restoring pre-sequence BPM.
    ///   - Live Tab 3 volume linkage:
    ///     * Voice AudioSource <- MainVolume x VoiceVolume (EffectiveVoiceVolume01)
    ///     * Cum SE AudioSource <- MainVolume x SeVolume (EffectiveSeVolume01)
    /// </summary>
    [DefaultExecutionOrder(12650)]
    public class PlayableVoiceAndCountdownController : MonoBehaviour
    {
        public enum SequencePhase
        {
            Idle = 0,
            CountdownClimax = 1,
            CumBeforeFinish = 2,
            PlayingFinish = 3,
            WaitingForContinue = 4,
            CumBeforeOutburst = 5,
            PlayingOutburst = 6,
            PlayingContinue = 7
        }

        private const float OnsetPeakRatioThreshold = 0.10f;
        private const float OnsetPreRollSec = 0.012f;
        private const float MinSkipOnsetSec = 0.025f;
        private const float InitialCycleStartTolerance01 = 0.08f;

        [Header("Scene References")]
        [SerializeField] private CharacterFaceExpressionController faceController;
        [SerializeField] private SettingsMenuController menuController;
        [SerializeField] private AdvancedSettingsController advancedSettings;
        [SerializeField] private SceneTransitionFader sceneFader;
        [SerializeField] private MotionTransitionPoseBlender motionPoseBlender;
        [SerializeField] private SoftBodyBreastController softBody;
        [SerializeField] private ClimaxCountdownHud countdownHud;
        [SerializeField] private PlayableCumEffectController cumEffectController;

        public event Action<bool> OnCumTriggered;

        [Header("Cum SE Clips (cum_1 / cum_2 / cum_3)")]
        [SerializeField] private AudioClip[] cumClips = Array.Empty<AudioClip>();
        [Range(0f, 1f)] [SerializeField] private float cumBaseVolume = 0.95f;
        [Range(0f, 1f)] [SerializeField] private float cumSpatialBlend = 0.55f;

        [Header("Voice & Timing Parameters")]
        [Min(1f)] [SerializeField] private float normalIntervalMinSec = 20f;
        [Min(1f)] [SerializeField] private float normalIntervalMaxSec = 80f;
        [Min(1f)] [SerializeField] private float climaxCountdownSec = 10f;
        [Tooltip("Delay (seconds) after Cum SE starts before Finish / N_Finish or Outburst / N_Outburst voice plays.")]
        [Range(0f, 5f)] [SerializeField] private float postCumVoiceDelaySec = 1.0f;
        [Tooltip("Target BPM during the post-Cum slowdown window (both single-press and double-press).")]
        [Range(5f, 140f)] [SerializeField] private float postCumSlowBpm = 30f;
        [Tooltip("Duration (seconds) of the 30 BPM slowdown after GPZ_Cum finishes playing.")]
        [Min(0.5f)] [SerializeField] private float postCumSlowDurationSec = 8f;
        [Min(0.5f)] [SerializeField] private float continueDelayAfterFinishSec = 8f;
        [Range(0.15f, 0.50f)] [SerializeField] private float doubleTapWindowSec = 0.28f;
        [Range(0.1f, 5.0f)] [SerializeField] private float minActiveBpm = 1.0f;

        private InputAction _pcTriggerAction;
        private InputAction _vrTriggerAction;
        private AudioSource _cumAudioSource;
        private Transform _cumAudioAnchor;

        private bool _eventsBound;
        private bool _volumeEventsBound;

        // Sequence & timer state
        private SequencePhase _phase = SequencePhase.Idle;
        private float _normalCountdownSec = 30f;
        private float _pendingSingleTapSec;
        private bool _pendingTapVirtualPlayback;
        private float _climaxCountdownRemainingSec;
        private float _climaxVoiceStartAtRemainingSec;
        private VoiceClipEntry _scheduledClimaxEntry;
        private bool _climaxVoiceStarted;
        private float _cumRemainingSec;
        private bool _pendingDelayedVoiceActive;
        private float _pendingDelayedVoiceRemainingSec;
        private VoiceCategory _pendingDelayedVoiceCategory = VoiceCategory.Finish;
        private bool _pendingDelayedVoiceIsOutburst;
        private float _postCumSlowRemainingSec;
        private float _savedPreSequenceBpm = 70f;
        private bool _hasSavedPreSequenceBpm;
        private float _continueDelayRemainingSec;
        private bool _virtualPlaybackMode;
        private float _voiceGraceAfterPlaySec;

        // Non-repeating shuffle memory & sequential cursor memory (for numbered Idling / N_Idling clips)
        private readonly Dictionary<VoiceCategory, int> _lastVoiceIndexByCategory = new Dictionary<VoiceCategory, int>();
        private readonly Dictionary<VoiceCategory, int> _sequentialVoiceCursorByCategory = new Dictionary<VoiceCategory, int>();
        private int _lastCumClipIdx = -1;
        private readonly Dictionary<AudioClip, float> _cumOnsetOffsetCache = new Dictionary<AudioClip, float>(4);
        private System.Random _rng = new System.Random(20261225);

        // Motion round-trip cycle start tracking (for Idling / N_Idling playback at cycle start)
        private bool _hasMotionCycleBaseline;
        private int _lastCycleSceneIndex = -1;
        private int _lastCycleMotionSlot = -1;
        private int _lastCycleStateHash;
        private int _lastCycleIndex;
        private float _lastCyclePhase01;
        private float _lastObservedAnimatorNormTime = float.NaN;
        private float _virtualCycleProgress;
        private int _lastVirtualCycleIndex;

        // Live volumes
        public float EffectiveVoiceVolume01 { get; private set; } =
            (AdvancedSettingsController.DefaultMainVolume / 100f) *
            (AdvancedSettingsController.DefaultVoiceVolume / 100f);
        public float EffectiveSeVolume01 { get; private set; } =
            (AdvancedSettingsController.DefaultMainVolume / 100f) *
            (AdvancedSettingsController.DefaultSeVolume / 100f);

        // Diagnostic & verification telemetry
        public SequencePhase Phase => _phase;
        public bool IsControlLockedBySequence =>
            _phase == SequencePhase.CountdownClimax ||
            _phase == SequencePhase.CumBeforeFinish ||
            _phase == SequencePhase.PlayingFinish ||
            _phase == SequencePhase.CumBeforeOutburst ||
            _phase == SequencePhase.PlayingOutburst;
        public float CountdownRemainingSec => _phase == SequencePhase.CountdownClimax ? _climaxCountdownRemainingSec : 0f;
        public float PostCumVoiceDelaySec => postCumVoiceDelaySec;
        public bool HasPendingDelayedVoice => _pendingDelayedVoiceActive;
        public float PostCumSlowRemainingSec => _postCumSlowRemainingSec;
        public const float VoiceIntervalMinLimitSec = 10f;
        public const float VoiceIntervalMaxLimitSec = 120f;

        public float NormalIntervalMinSec => normalIntervalMinSec;
        public float NormalIntervalMaxSec => normalIntervalMaxSec;
        public float NormalIntervalRemainingSec => _normalCountdownSec;
        public float ScheduledClimaxTriggerAtRemainingSec => _climaxVoiceStartAtRemainingSec;
        public bool ClimaxVoiceStarted => _climaxVoiceStarted;
        public string LastPlayedVoiceClipId { get; private set; } = string.Empty;
        public VoiceCategory LastPlayedVoiceCategory { get; private set; } = VoiceCategory.Normal;
        public VoiceCategory LastPlayedNonIdlingVoiceCategory { get; private set; } = VoiceCategory.Normal;
        public string LastPlayedIdlingClipId { get; private set; } = string.Empty;
        public string LastPlayedCumClipName { get; private set; } = string.Empty;
        public int NormalPlayCount { get; private set; }
        public int IdlingPlayCount { get; private set; }
        public int ChangePlayCount { get; private set; }
        public int ChangedPlayCount { get; private set; }
        public int ClimaxPlayCount { get; private set; }
        public int CumPlayCount { get; private set; }
        public int FinishPlayCount { get; private set; }
        public int ContinuePlayCount { get; private set; }
        public int OutburstPlayCount { get; private set; }
        public int CumClipCount => CountValidClips(cumClips);
        public bool HasCompleteAssets =>
            CumClipCount == 3 &&
            faceController != null &&
            faceController.library != null &&
            faceController.library.clips != null &&
            faceController.library.clips.Count >= 41 &&
            faceController.library.GetClipsByCategory(VoiceCategory.Idling).Count >= 3 &&
            faceController.library.GetClipsByCategory(VoiceCategory.N_Idling).Count >= 3 &&
            countdownHud != null;

        private void Awake()
        {
            ResolveReferencesIfNeeded();
            EnsureCumAudioSource();
            PrewarmCumOnsetCache();
            SetupInputActions();
            SyncVolumesFromAdvancedSettings();
            BindEvents();
            RollNextNormalInterval();
        }

        private void OnEnable()
        {
            ResolveReferencesIfNeeded();
            EnsureCumAudioSource();
            SyncVolumesFromAdvancedSettings();
            BindEvents();
            if (!DemoEditionPolicy.IsDemoEdition)
            {
                _pcTriggerAction?.Enable();
                _vrTriggerAction?.Enable();
            }
            else if (countdownHud != null)
            {
                countdownHud.Hide();
            }
        }

        private void OnDisable()
        {
            _pcTriggerAction?.Disable();
            _vrTriggerAction?.Disable();
            UnbindEvents();
            CancelActiveSequence(releaseLock: true);
        }

        private void OnDestroy()
        {
            UnbindEvents();
            if (_pcTriggerAction != null)
            {
                _pcTriggerAction.performed -= OnPcLeftClickPerformed;
                _pcTriggerAction.Dispose();
                _pcTriggerAction = null;
            }
            if (_vrTriggerAction != null)
            {
                _vrTriggerAction.performed -= OnVrTriggerPerformed;
                _vrTriggerAction.Dispose();
                _vrTriggerAction = null;
            }
        }

        private void Update()
        {
            if (!Application.isPlaying)
                return;

            StepSimulation(Time.deltaTime, virtualPlayback: false);
        }

        public void EditorBindCumEffectController(PlayableCumEffectController cum)
        {
            cumEffectController = cum;
        }

        public void EditorBindReferences(
            CharacterFaceExpressionController face,
            SettingsMenuController menu,
            AdvancedSettingsController advanced,
            SceneTransitionFader fader,
            MotionTransitionPoseBlender blender,
            SoftBodyBreastController breastController,
            ClimaxCountdownHud hud)
        {
            faceController = face;
            menuController = menu;
            advancedSettings = advanced;
            sceneFader = fader;
            motionPoseBlender = blender;
            softBody = breastController;
            countdownHud = hud;
        }

        public void EditorAssignCumClips(AudioClip[] clips)
        {
            cumClips = clips ?? Array.Empty<AudioClip>();
        }

        public void ResetDiagnosticsAndState(int deterministicSeed = 0)
        {
            ResolveReferencesIfNeeded();
            BindEvents();
            if (deterministicSeed > 0)
                _rng = new System.Random(deterministicSeed);

            CancelActiveSequence(releaseLock: true);
            NormalPlayCount = 0;
            IdlingPlayCount = 0;
            ChangePlayCount = 0;
            ChangedPlayCount = 0;
            ClimaxPlayCount = 0;
            CumPlayCount = 0;
            FinishPlayCount = 0;
            ContinuePlayCount = 0;
            OutburstPlayCount = 0;
            LastPlayedVoiceClipId = string.Empty;
            LastPlayedVoiceCategory = VoiceCategory.Normal;
            LastPlayedNonIdlingVoiceCategory = VoiceCategory.Normal;
            LastPlayedIdlingClipId = string.Empty;
            LastPlayedCumClipName = string.Empty;
            _pendingSingleTapSec = 0f;
            _lastVoiceIndexByCategory.Clear();
            _sequentialVoiceCursorByCategory.Clear();
            _lastCumClipIdx = -1;
            ResetMotionCycleTracking();
            RollNextNormalInterval();
        }

        public void SetDeterministicSeedForTesting(int seed)
        {
            _rng = new System.Random(seed);
        }

        /// <summary>
        /// Simulates a PC Left Click / VR Trigger press through the single-vs-double tap classifier.
        /// </summary>
        public void NotifyTriggerInputPress(bool virtualPlayback = false)
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return;
            if (IsControlLockedBySequence)
                return;
            if (sceneFader != null && sceneFader.IsFading)
                return;

            if (_pendingSingleTapSec > 0f)
            {
                // Second press within double-tap window -> immediate Outburst sequence!
                _pendingSingleTapSec = 0f;
                TriggerDoublePressOutburst(virtualPlayback);
                return;
            }

            _pendingSingleTapSec = doubleTapWindowSec;
            _pendingTapVirtualPlayback = virtualPlayback;
        }

        /// <summary>
        /// Immediately starts the Single-Press 10-second Climax Countdown -> simultaneous Cum + Finish
        /// -> 8s 30 BPM slowdown -> 8s 0 BPM WaitingForContinue -> Continue sequence.
        /// </summary>
        public bool TriggerSinglePressClimax(bool virtualPlayback = false)
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return false;
            if (IsControlLockedBySequence)
                return false;

            ResolveReferencesIfNeeded();
            BindEvents();
            SyncVolumesFromAdvancedSettings();

            bool preserveSavedBpm = _phase == SequencePhase.WaitingForContinue && _hasSavedPreSequenceBpm;
            _virtualPlaybackMode = virtualPlayback;
            _pendingSingleTapSec = 0f;
            _continueDelayRemainingSec = 0f;
            _postCumSlowRemainingSec = 0f;
            if (!preserveSavedBpm)
            {
                _savedPreSequenceBpm = menuController != null ? menuController.CurrentBpm : 70f;
                _hasSavedPreSequenceBpm = true;
            }
            else if (menuController != null)
            {
                // Resume pre-sequence BPM immediately so the 10s countdown plays at the user's original speed.
                menuController.SetBpmFromSequence(_savedPreSequenceBpm);
            }

            // Lock all motion/scene switching & BPM changes immediately
            if (menuController != null)
                menuController.SetSequenceControlLocked(true);

            if (faceController != null)
            {
                faceController.StopVoice();
                faceController.SetExcitedFlag(true);
            }

            VoiceCategory climaxCat = IsNSeriesActive() ? VoiceCategory.N_Climax : VoiceCategory.Climax;
            _scheduledClimaxEntry = PickNonRepeatingVoiceEntry(climaxCat);
            float clipDur = _scheduledClimaxEntry != null ? Mathf.Max(0.1f, _scheduledClimaxEntry.durationSec) : 0f;

            _climaxCountdownRemainingSec = climaxCountdownSec;
            _climaxVoiceStartAtRemainingSec = Mathf.Clamp(clipDur, 0.05f, climaxCountdownSec);
            _climaxVoiceStarted = false;
            _phase = SequencePhase.CountdownClimax;

            if (countdownHud != null)
                countdownHud.Show(_climaxCountdownRemainingSec, climaxCountdownSec);

            // If clip duration >= 10s, start climax voice immediately at t=0
            if (_scheduledClimaxEntry != null && _climaxCountdownRemainingSec <= _climaxVoiceStartAtRemainingSec + 0.001f)
            {
                StartScheduledClimaxVoice();
            }

            return true;
        }

        /// <summary>
        /// Immediately starts the Double-Press simultaneous Cum + Outburst -> 8s 30 BPM slowdown
        /// -> 8s 0 BPM WaitingForContinue -> Continue sequence.
        /// </summary>
        public bool TriggerDoublePressOutburst(bool virtualPlayback = false)
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return false;
            if (IsControlLockedBySequence)
                return false;

            ResolveReferencesIfNeeded();
            BindEvents();
            SyncVolumesFromAdvancedSettings();

            bool preserveSavedBpm = _phase == SequencePhase.WaitingForContinue && _hasSavedPreSequenceBpm;
            _virtualPlaybackMode = virtualPlayback;
            _pendingSingleTapSec = 0f;
            _continueDelayRemainingSec = 0f;
            _postCumSlowRemainingSec = 0f;
            if (!preserveSavedBpm)
            {
                _savedPreSequenceBpm = menuController != null ? menuController.CurrentBpm : 70f;
                _hasSavedPreSequenceBpm = true;
            }

            if (menuController != null)
                menuController.SetSequenceControlLocked(true);

            if (countdownHud != null)
                countdownHud.Hide();

            if (faceController != null)
            {
                faceController.StopVoice();
                faceController.SetExcitedFlag(true);
            }

            StartCumAudio(virtualPlayback, isDoublePress: true);
            VoiceCategory outburstCat = IsNSeriesActive() ? VoiceCategory.N_Outburst : VoiceCategory.Outburst;
            ScheduleDelayedPostCumVoice(outburstCat, isOutburst: true, virtualPlayback: virtualPlayback);
            _phase = SequencePhase.CumBeforeOutburst;
            return true;
        }

        /// <summary>
        /// Deterministic per-frame simulation step. Called from Update() in PlayMode and callable directly
        /// in EditMode batch verification (pass virtualPlayback=true to step voice/cum clocks headlessly).
        /// </summary>
        public void StepSimulation(float dt, bool virtualPlayback = false)
        {
            if (dt <= 0f)
                return;

            ResolveReferencesIfNeeded();
            BindEvents();
            SyncVolumesFromAdvancedSettings();
            UpdateCumAnchorPosition();

            if (_voiceGraceAfterPlaySec > 0f)
                _voiceGraceAfterPlaySec = Mathf.Max(0f, _voiceGraceAfterPlaySec - dt);

            // 1. Single-tap vs double-tap disambiguation timer
            if (_pendingSingleTapSec > 0f)
            {
                _pendingSingleTapSec -= dt;
                if (_pendingSingleTapSec <= 0f)
                {
                    _pendingSingleTapSec = 0f;
                    TriggerSinglePressClimax(_pendingTapVirtualPlayback || virtualPlayback);
                }
            }

            // 2. Step virtual voice clock in headless tests (PlayMode advances via CharacterFaceExpressionController.LateUpdate)
            if (virtualPlayback && faceController != null)
                faceController.StepSimulation(dt);

            // 3. State machine progression
            if (_phase != SequencePhase.Idle)
                PollMotionCycleStart(dt, virtualPlayback);

            switch (_phase)
            {
                case SequencePhase.Idle:
                    StepIdleNormalScheduler(dt, virtualPlayback);
                    break;

                case SequencePhase.CountdownClimax:
                    StepCountdownClimax(dt, virtualPlayback);
                    break;

                case SequencePhase.CumBeforeFinish:
                    StepPendingDelayedVoice(dt, virtualPlayback || _virtualPlaybackMode);
                    if (HasCumFinished(dt, virtualPlayback))
                    {
                        BeginPostCumSlowdown();
                        // Finish starts postCumVoiceDelaySec (1.0s) after Cum SE; enter PlayingFinish to wait for both Finish & 8s 30 BPM slowdown
                        _phase = SequencePhase.PlayingFinish;
                    }
                    break;

                case SequencePhase.PlayingFinish:
                    StepPendingDelayedVoice(dt, virtualPlayback || _virtualPlaybackMode);
                    StepPostCumSlowdown(dt);
                    if (!_pendingDelayedVoiceActive && _voiceGraceAfterPlaySec <= 0f && !IsFaceSpeaking() && _postCumSlowRemainingSec <= 0f)
                    {
                        FinishClimaxSequenceAndUnlock();
                    }
                    break;

                case SequencePhase.WaitingForContinue:
                    _continueDelayRemainingSec -= dt;
                    if (_continueDelayRemainingSec <= 0f)
                    {
                        _continueDelayRemainingSec = 0f;
                        RestorePreSequenceBpmIfSaved();
                        if (!IsNSeriesActive() && !IsTransitionOrFading() && PlayCategoryVoice(VoiceCategory.Continue, virtualPlayback))
                        {
                            ContinuePlayCount++;
                            _phase = SequencePhase.PlayingContinue;
                        }
                        else
                        {
                            ReturnToIdleExpression();
                        }
                    }
                    break;

                case SequencePhase.PlayingContinue:
                    if (_voiceGraceAfterPlaySec <= 0f && !IsFaceSpeaking())
                    {
                        ReturnToIdleExpression();
                    }
                    break;

                case SequencePhase.CumBeforeOutburst:
                    StepPendingDelayedVoice(dt, virtualPlayback || _virtualPlaybackMode);
                    if (HasCumFinished(dt, virtualPlayback))
                    {
                        BeginPostCumSlowdown();
                        // Outburst/N_Outburst starts postCumVoiceDelaySec (1.0s) after Cum SE; wait for both voice & 8s 30 BPM slowdown
                        _phase = SequencePhase.PlayingOutburst;
                    }
                    break;

                case SequencePhase.PlayingOutburst:
                    StepPendingDelayedVoice(dt, virtualPlayback || _virtualPlaybackMode);
                    StepPostCumSlowdown(dt);
                    if (!_pendingDelayedVoiceActive && _voiceGraceAfterPlaySec <= 0f && !IsFaceSpeaking() && _postCumSlowRemainingSec <= 0f)
                    {
                        FinishOutburstSequenceAndUnlock();
                    }
                    break;
            }
        }

        private void StepIdleNormalScheduler(float dt, bool virtualPlayback)
        {
            bool motionCycleStarted = PollMotionCycleStart(dt, virtualPlayback);

            // Suppress Normal & Idling voices when paused (0 BPM), transitioning, fading,
            // or any non-idling voice (Normal/Change/Changed/N_Normal/N_Change/etc.) is already speaking.
            if (!IsMotionActivelyPlaying() || IsTransitionOrFading() || IsNonIdlingVoiceSpeaking())
                return;

            // Demo Edition (PzSimDemo): omit Normal periodic voices; play Idling clips ONLY at motion cycle start.
            if (!DemoEditionPolicy.IsDemoEdition)
            {
                // Keep Normal periodic countdown advancing even while a short Idling/N_Idling clip plays
                // so the 20..80s Normal interval stays accurate.
                _normalCountdownSec -= dt;
                if (_normalCountdownSec <= 0f)
                {
                    // Let any in-flight short Idling clip finish cleanly before speaking Normal,
                    // while suppressing any new Idling trigger.
                    if (IsFaceSpeaking() || _voiceGraceAfterPlaySec > 0f)
                        return;

                    VoiceCategory normalCat = IsNSeriesActive() ? VoiceCategory.N_Normal : VoiceCategory.Normal;
                    if (PlayCategoryVoice(normalCat, virtualPlayback))
                        NormalPlayCount++;
                    RollNextNormalInterval();
                    return;
                }
            }

            // When no voice is playing, trigger sequential Idling (Normal) or N_Idling (NSeries)
            // strictly at the start of each round-trip motion cycle.
            if (motionCycleStarted && !IsFaceSpeaking() && _voiceGraceAfterPlaySec <= 0f)
            {
                VoiceCategory idlingCat = DemoEditionPolicy.IsDemoEdition
                    ? VoiceCategory.Idling
                    : (IsNSeriesActive() ? VoiceCategory.N_Idling : VoiceCategory.Idling);
                VoiceClipEntry entry = PickSequentialVoiceEntry(idlingCat);
                if (PlaySpecificVoiceEntry(entry, virtualPlayback))
                {
                    IdlingPlayCount++;
                    LastPlayedIdlingClipId = entry.clipId;
                }
            }
        }

        private void ResetMotionCycleTracking()
        {
            _hasMotionCycleBaseline = false;
            _lastCycleSceneIndex = -1;
            _lastCycleMotionSlot = -1;
            _lastCycleStateHash = 0;
            _lastCycleIndex = 0;
            _lastCyclePhase01 = 0f;
            _lastObservedAnimatorNormTime = float.NaN;
            _virtualCycleProgress = 0f;
            _lastVirtualCycleIndex = 0;
        }

        private bool PollMotionCycleStart(float dt, bool virtualPlayback)
        {
            int curScene = menuController != null ? menuController.ActiveSceneIndex : -1;
            int curSlot = menuController != null ? menuController.ActiveMotionSlotIndex : -1;
            bool isActiveMotion = IsMotionActivelyPlaying();
            bool isBlocked = IsTransitionOrFading();

            int stateHash = 0;
            float totalCycles = 0f;
            float phase01 = 0f;
            float rawNorm = 0f;
            bool hasAnim = menuController != null &&
                           menuController.TrySampleMotionCycleProgress(
                               out stateHash,
                               out totalCycles,
                               out phase01,
                               out rawNorm);

            bool hadBaseline = _hasMotionCycleBaseline;
            bool stateChanged = !hadBaseline ||
                                curScene != _lastCycleSceneIndex ||
                                curSlot != _lastCycleMotionSlot ||
                                (hasAnim && stateHash != _lastCycleStateHash);

            bool animatorAdvanced = hasAnim &&
                                    !float.IsNaN(_lastObservedAnimatorNormTime) &&
                                    Mathf.Abs(rawNorm - _lastObservedAnimatorNormTime) > 1e-6f;

            // Use live Animator progress whenever in PlayMode or when headless tests step Animator.Update(dt).
            if (hasAnim && (!virtualPlayback || animatorAdvanced || stateChanged))
            {
                int curCycleIndex = Mathf.FloorToInt(totalCycles + 1e-5f);
                if (stateChanged)
                {
                    _hasMotionCycleBaseline = true;
                    _lastCycleSceneIndex = curScene;
                    _lastCycleMotionSlot = curSlot;
                    _lastCycleStateHash = stateHash;
                    _lastCycleIndex = curCycleIndex;
                    _lastCyclePhase01 = phase01;
                    _lastObservedAnimatorNormTime = rawNorm;
                    _virtualCycleProgress = totalCycles;
                    _lastVirtualCycleIndex = curCycleIndex;
                    return !hadBaseline && isActiveMotion && !isBlocked && phase01 <= InitialCycleStartTolerance01;
                }

                bool wrapped = false;
                if (isActiveMotion && !isBlocked)
                {
                    if (curCycleIndex > _lastCycleIndex)
                        wrapped = true;
                    else if (curCycleIndex < _lastCycleIndex && _lastCyclePhase01 >= 0.80f && phase01 <= 0.15f)
                        wrapped = true;
                }

                _lastCycleIndex = curCycleIndex;
                _lastCyclePhase01 = phase01;
                _lastObservedAnimatorNormTime = rawNorm;
                _virtualCycleProgress = totalCycles;
                _lastVirtualCycleIndex = curCycleIndex;
                return wrapped;
            }

            // Headless virtualPlayback fallback when StepSimulation(dt, virtualPlayback:true) runs without Animator.Update(dt).
            if (virtualPlayback)
            {
                if (stateChanged)
                {
                    _hasMotionCycleBaseline = true;
                    _lastCycleSceneIndex = curScene;
                    _lastCycleMotionSlot = curSlot;
                    if (hasAnim)
                    {
                        _lastCycleStateHash = stateHash;
                        _lastObservedAnimatorNormTime = rawNorm;
                        _virtualCycleProgress = totalCycles;
                    }
                    else
                    {
                        _virtualCycleProgress = 0f;
                    }
                    _lastVirtualCycleIndex = Mathf.FloorToInt(_virtualCycleProgress + 1e-5f);
                    float vPhase = Mathf.Repeat(_virtualCycleProgress, 1f);
                    return !hadBaseline && isActiveMotion && !isBlocked && vPhase <= InitialCycleStartTolerance01;
                }

                if (isActiveMotion && !isBlocked)
                {
                    float bpm = menuController != null ? menuController.CurrentBpm : 0f;
                    _virtualCycleProgress += (bpm / 60f) * dt;
                    int vIdx = Mathf.FloorToInt(_virtualCycleProgress + 1e-5f);
                    bool wrapped = vIdx > _lastVirtualCycleIndex;
                    _lastVirtualCycleIndex = vIdx;
                    return wrapped;
                }
            }

            return false;
        }

        private void StepCountdownClimax(float dt, bool virtualPlayback)
        {
            _climaxCountdownRemainingSec -= dt;

            if (!_climaxVoiceStarted && _scheduledClimaxEntry != null &&
                _climaxCountdownRemainingSec <= _climaxVoiceStartAtRemainingSec)
            {
                StartScheduledClimaxVoice();
            }

            if (_climaxCountdownRemainingSec > 0f)
            {
                if (countdownHud != null)
                    countdownHud.UpdateCountdown(_climaxCountdownRemainingSec, climaxCountdownSec);
                return;
            }

            // Countdown hit 0.0s -> hide red ring cleanly and fire GPZ_Cum SE + Finish voice simultaneously!
            _climaxCountdownRemainingSec = 0f;
            if (countdownHud != null)
                countdownHud.Hide();

            bool vMode = virtualPlayback || _virtualPlaybackMode;
            StartCumAudio(vMode, isDoublePress: false);
            VoiceCategory finishCat = IsNSeriesActive() ? VoiceCategory.N_Finish : VoiceCategory.Finish;
            ScheduleDelayedPostCumVoice(finishCat, isOutburst: false, virtualPlayback: vMode);
            _phase = SequencePhase.CumBeforeFinish;
        }

        private void ScheduleDelayedPostCumVoice(VoiceCategory category, bool isOutburst, bool virtualPlayback)
        {
            float delay = Mathf.Max(0f, postCumVoiceDelaySec);
            if (delay <= 0.0001f)
            {
                _pendingDelayedVoiceActive = false;
                _pendingDelayedVoiceRemainingSec = 0f;
                if (PlayCategoryVoice(category, virtualPlayback))
                {
                    if (isOutburst) OutburstPlayCount++;
                    else FinishPlayCount++;
                }
                return;
            }

            _pendingDelayedVoiceActive = true;
            _pendingDelayedVoiceRemainingSec = delay;
            _pendingDelayedVoiceCategory = category;
            _pendingDelayedVoiceIsOutburst = isOutburst;
        }

        private void StepPendingDelayedVoice(float dt, bool virtualPlayback)
        {
            if (!_pendingDelayedVoiceActive)
                return;

            _pendingDelayedVoiceRemainingSec -= dt;
            if (_pendingDelayedVoiceRemainingSec <= 0.0001f)
            {
                _pendingDelayedVoiceActive = false;
                _pendingDelayedVoiceRemainingSec = 0f;
                if (PlayCategoryVoice(_pendingDelayedVoiceCategory, virtualPlayback))
                {
                    if (_pendingDelayedVoiceIsOutburst) OutburstPlayCount++;
                    else FinishPlayCount++;
                }
            }
        }

        private void StartScheduledClimaxVoice()
        {
            _climaxVoiceStarted = true;
            if (_scheduledClimaxEntry == null)
                return;

            if (PlaySpecificVoiceEntry(_scheduledClimaxEntry, _virtualPlaybackMode))
                ClimaxPlayCount++;
        }

        private void BeginPostCumSlowdown()
        {
            _postCumSlowRemainingSec = postCumSlowDurationSec;
            if (menuController != null)
                menuController.SetBpmFromSequence(postCumSlowBpm);
        }

        private void StepPostCumSlowdown(float dt)
        {
            if (_postCumSlowRemainingSec <= 0f)
                return;

            _postCumSlowRemainingSec = Mathf.Max(0f, _postCumSlowRemainingSec - dt);
        }

        private void RestorePreSequenceBpmIfSaved()
        {
            if (!_hasSavedPreSequenceBpm)
                return;

            _hasSavedPreSequenceBpm = false;
            if (menuController != null)
                menuController.SetBpmFromSequence(_savedPreSequenceBpm);
        }

        private void FinishClimaxSequenceAndUnlock()
        {
            EnterPostUnlockContinueOrIdle();
        }

        private void FinishOutburstSequenceAndUnlock()
        {
            EnterPostUnlockContinueOrIdle();
        }

        /// <summary>
        /// Unlocks controls once both Finish/Outburst voice AND 8s 30 BPM slowdown complete.
        /// Both Normal and NSeries scenes hold 0 BPM during the 8-second post-unlock interval:
        ///   - Normal scenes play Continue after 8s, restore pre-sequence BPM, and return to DefaultIdle once Continue ends.
        ///   - NSeries scenes (no n_continue clips) restore pre-sequence BPM after 8s and return to N_Base.
        ///   - Any user scene/motion/speed change during the 8s interval cancels Continue and returns to Idle expression.
        /// </summary>
        private void EnterPostUnlockContinueOrIdle()
        {
            if (menuController != null)
                menuController.SetSequenceControlLocked(false);

            RollNextNormalInterval();

            if (menuController != null)
                menuController.SetBpmFromSequence(0f);
            _continueDelayRemainingSec = continueDelayAfterFinishSec;
            _phase = SequencePhase.WaitingForContinue;
        }

        private void ReturnToIdleExpression()
        {
            if (faceController != null)
                faceController.SetExcitedFlag(false);
            RollNextNormalInterval();
            _phase = SequencePhase.Idle;
        }

        private void CancelActiveSequence(bool releaseLock)
        {
            _phase = SequencePhase.Idle;
            _pendingSingleTapSec = 0f;
            _climaxCountdownRemainingSec = 0f;
            _climaxVoiceStarted = false;
            _scheduledClimaxEntry = null;
            _cumRemainingSec = 0f;
            _pendingDelayedVoiceActive = false;
            _pendingDelayedVoiceRemainingSec = 0f;
            _postCumSlowRemainingSec = 0f;
            _continueDelayRemainingSec = 0f;

            RestorePreSequenceBpmIfSaved();
            if (faceController != null)
                faceController.SetExcitedFlag(false);
            if (countdownHud != null)
                countdownHud.Hide();
            if (_cumAudioSource != null && _cumAudioSource.isPlaying)
                _cumAudioSource.Stop();
            if (releaseLock && menuController != null)
                menuController.SetSequenceControlLocked(false);
        }

        private void HandleMotionSelectionTriggered(
            int motionSlotIndex,
            SettingsUiSceneCatalog.MotionEntry motion,
            bool isAutoTransition)
        {
            if (DemoEditionPolicy.IsDemoEdition)
                return;
            if (IsControlLockedBySequence)
                return;

            // Cancel any pending 8s Continue wait and reset Normal interval to prevent overlap
            CancelPendingContinueIfWaiting(restorePreSequenceBpm: true);
            RollNextNormalInterval();

            VoiceCategory cat;
            if (IsNSeriesActive())
            {
                // 膝立ち B では手動・自動遷移とも N 系 change を再生
                cat = VoiceCategory.N_Change;
            }
            else
            {
                cat = isAutoTransition ? VoiceCategory.Changed : VoiceCategory.Change;
            }

            bool virtualMode = !Application.isPlaying;
            if (PlayCategoryVoice(cat, virtualMode))
            {
                if (cat == VoiceCategory.Changed)
                    ChangedPlayCount++;
                else
                    ChangePlayCount++;
            }
        }

        private void HandleSceneChanged(int sceneIndex, SettingsUiSceneCatalog.SceneEntry scene)
        {
            if (IsControlLockedBySequence)
                return;

            CancelPendingContinueIfWaiting(restorePreSequenceBpm: true);
            RollNextNormalInterval();

            if (menuController != null && menuController.IsSuppressingVoiceEvents)
                return;

            // Play Change / N_Change on scene switch (both Normal and N-Series scenes)
            VoiceCategory cat = (scene != null && scene.expressionSceneMode == ExpressionSceneMode.NSeries) || IsNSeriesActive()
                ? VoiceCategory.N_Change
                : VoiceCategory.Change;

            if (PlayCategoryVoice(cat, !Application.isPlaying))
                ChangePlayCount++;
        }

        private void HandleBpmAndSpeedChanged(float newBpm, float newSpeed)
        {
            if (menuController != null && menuController.IsApplyingSequenceBpm)
                return;

            // Any user/auto speed change during the 8s Continue wait cancels Continue and preserves the new BPM
            CancelPendingContinueIfWaiting(restorePreSequenceBpm: false);
        }

        private void CancelPendingContinueIfWaiting(bool restorePreSequenceBpm)
        {
            if (_phase != SequencePhase.WaitingForContinue && _phase != SequencePhase.PlayingContinue)
                return;

            _continueDelayRemainingSec = 0f;
            if (restorePreSequenceBpm)
                RestorePreSequenceBpmIfSaved();
            else
                _hasSavedPreSequenceBpm = false;

            ReturnToIdleExpression();
        }

        private void StartCumAudio(bool virtualPlayback, bool isDoublePress = false)
        {
            EnsureCumAudioSource();
            AudioClip clip = PickNonRepeatingCumClip();
            CumPlayCount++;
            LastPlayedCumClipName = clip != null ? clip.name : string.Empty;

            if (OnCumTriggered != null)
                OnCumTriggered.Invoke(isDoublePress);
            else if (cumEffectController != null)
                cumEffectController.TriggerCum();

            if (clip == null)
            {
                _cumRemainingSec = 0f;
                return;
            }

            float startOffset = ResolveCumOnsetOffsetSec(clip);
            _cumRemainingSec = Mathf.Max(0.25f, clip.length - startOffset);

            if (!virtualPlayback && Application.isPlaying && _cumAudioSource != null)
            {
                _cumAudioSource.Stop();
                _cumAudioSource.clip = clip;
                _cumAudioSource.volume = Mathf.Clamp01(cumBaseVolume * EffectiveSeVolume01);
                _cumAudioSource.pitch = 1f;
                _cumAudioSource.time = Mathf.Clamp(startOffset, 0f, Mathf.Max(0f, clip.length - 0.05f));
                _cumAudioSource.Play();
            }
        }

        private bool HasCumFinished(float dt, bool virtualPlayback)
        {
            _cumRemainingSec -= dt;
            if (virtualPlayback || !Application.isPlaying || _cumAudioSource == null)
                return _cumRemainingSec <= 0f;

            return !_cumAudioSource.isPlaying || _cumRemainingSec <= -0.15f;
        }

        private bool PlayCategoryVoice(VoiceCategory category, bool virtualPlayback)
        {
            VoiceClipEntry entry = PickNonRepeatingVoiceEntry(category);
            return PlaySpecificVoiceEntry(entry, virtualPlayback);
        }

        private bool PlaySpecificVoiceEntry(VoiceClipEntry entry, bool virtualPlayback)
        {
            if (entry == null || faceController == null)
                return false;

            ApplyVoiceVolumeToFaceAudioSource();
            bool ok = (virtualPlayback || !Application.isPlaying)
                ? faceController.StartVirtualClip(entry.clipId)
                : faceController.PlayClip(entry.clipId, interrupt: true);

            if (ok)
            {
                LastPlayedVoiceClipId = entry.clipId;
                LastPlayedVoiceCategory = entry.category;
                if (!IsIdlingCategory(entry.category))
                    LastPlayedNonIdlingVoiceCategory = entry.category;
                _voiceGraceAfterPlaySec = 0.05f;
            }
            return ok;
        }

        private VoiceClipEntry PickSequentialVoiceEntry(VoiceCategory category)
        {
            if (faceController == null || faceController.library == null)
                return null;

            List<VoiceClipEntry> candidates = faceController.library.GetClipsByCategory(category);
            if (candidates == null || candidates.Count == 0)
                return null;

            _sequentialVoiceCursorByCategory.TryGetValue(category, out int cursor);
            int chosen = ((cursor % candidates.Count) + candidates.Count) % candidates.Count;
            _sequentialVoiceCursorByCategory[category] = (chosen + 1) % candidates.Count;
            return candidates[chosen];
        }

        private VoiceClipEntry PickNonRepeatingVoiceEntry(VoiceCategory category)
        {
            if (faceController == null || faceController.library == null)
                return null;

            List<VoiceClipEntry> candidates = faceController.library.GetClipsByCategory(category);
            if (candidates == null || candidates.Count == 0)
                return null;

            if (candidates.Count == 1)
            {
                _lastVoiceIndexByCategory[category] = 0;
                return candidates[0];
            }

            _lastVoiceIndexByCategory.TryGetValue(category, out int lastIdx);
            if (!_lastVoiceIndexByCategory.ContainsKey(category))
                lastIdx = -1;

            int chosen = _rng.Next(0, candidates.Count);
            if (chosen == lastIdx)
                chosen = (chosen + 1 + _rng.Next(0, candidates.Count - 1)) % candidates.Count;

            _lastVoiceIndexByCategory[category] = chosen;
            return candidates[chosen];
        }

        private AudioClip PickNonRepeatingCumClip()
        {
            if (cumClips == null || cumClips.Length == 0)
                return null;

            int valid = CountValidClips(cumClips);
            if (valid == 0)
                return null;

            if (valid == 1)
            {
                for (int i = 0; i < cumClips.Length; i++)
                {
                    if (cumClips[i] != null)
                    {
                        _lastCumClipIdx = i;
                        return cumClips[i];
                    }
                }
            }

            for (int attempt = 0; attempt < 6; attempt++)
            {
                int idx = _rng.Next(0, cumClips.Length);
                if (cumClips[idx] != null && idx != _lastCumClipIdx)
                {
                    _lastCumClipIdx = idx;
                    return cumClips[idx];
                }
            }

            for (int i = 0; i < cumClips.Length; i++)
            {
                int idx = (Mathf.Max(0, _lastCumClipIdx) + 1 + i) % cumClips.Length;
                if (cumClips[idx] != null)
                {
                    _lastCumClipIdx = idx;
                    return cumClips[idx];
                }
            }
            return null;
        }

        private bool IsNSeriesActive()
        {
            if (faceController != null)
                return faceController.SceneMode == ExpressionSceneMode.NSeries;
            if (menuController != null && menuController.Catalog != null &&
                menuController.ActiveSceneIndex >= 0 && menuController.ActiveSceneIndex < menuController.Catalog.scenes.Length)
            {
                var sc = menuController.Catalog.scenes[menuController.ActiveSceneIndex];
                return sc != null && sc.expressionSceneMode == ExpressionSceneMode.NSeries;
            }
            return false;
        }

        private bool IsMotionActivelyPlaying()
        {
            if (menuController == null)
                return false;
            return menuController.CurrentBpm >= minActiveBpm && menuController.CurrentMotionSpeed > 0.001f;
        }

        private bool IsTransitionOrFading()
        {
            if (sceneFader != null && (sceneFader.IsFading || sceneFader.CurrentAlpha > 0.05f))
                return true;
            if (motionPoseBlender != null && motionPoseBlender.IsBlending)
                return true;
            return false;
        }

        private bool IsFaceSpeaking()
        {
            return faceController != null && faceController.IsSpeaking;
        }

        private static bool IsIdlingCategory(VoiceCategory category)
        {
            return category == VoiceCategory.Idling || category == VoiceCategory.N_Idling;
        }

        private bool IsIdlingVoiceSpeaking()
        {
            return IsFaceSpeaking() &&
                   faceController.ActiveClip != null &&
                   IsIdlingCategory(faceController.ActiveClip.category);
        }

        private bool IsNonIdlingVoiceSpeaking()
        {
            return IsFaceSpeaking() && !IsIdlingVoiceSpeaking();
        }

        public void SetNormalIntervalRange(float minSec, float maxSec)
        {
            float lo = Mathf.Clamp(Mathf.Min(minSec, maxSec), VoiceIntervalMinLimitSec, VoiceIntervalMaxLimitSec);
            float hi = Mathf.Clamp(Mathf.Max(minSec, maxSec), lo, VoiceIntervalMaxLimitSec);
            bool changed = Mathf.Abs(normalIntervalMinSec - lo) > 1e-3f || Mathf.Abs(normalIntervalMaxSec - hi) > 1e-3f;
            normalIntervalMinSec = lo;
            normalIntervalMaxSec = hi;
            if (changed && (_normalCountdownSec < lo || _normalCountdownSec > hi || _normalCountdownSec <= 0f))
                RollNextNormalInterval();
        }

        private void RollNextNormalInterval()
        {
            float lo = Mathf.Min(normalIntervalMinSec, normalIntervalMaxSec);
            float hi = Mathf.Max(normalIntervalMinSec, normalIntervalMaxSec);
            _normalCountdownSec = lo + (float)_rng.NextDouble() * (hi - lo);
        }

        private void SetupInputActions()
        {
            if (_pcTriggerAction == null)
            {
                _pcTriggerAction = new InputAction("ClimaxTriggerPC", InputActionType.Button);
                _pcTriggerAction.AddBinding("<Mouse>/leftButton");
                _pcTriggerAction.performed += OnPcLeftClickPerformed;
            }

            if (_vrTriggerAction == null)
            {
                _vrTriggerAction = new InputAction("ClimaxTriggerVR", InputActionType.Button);
                // OpenXR standard usage tag {TriggerButton} + explicit triggerPressed fallback
                _vrTriggerAction.AddBinding("<XRController>{RightHand}/{TriggerButton}");
                _vrTriggerAction.AddBinding("<XRController>{LeftHand}/{TriggerButton}");
                _vrTriggerAction.AddBinding("<XRController>{RightHand}/triggerPressed");
                _vrTriggerAction.AddBinding("<XRController>{LeftHand}/triggerPressed");
                _vrTriggerAction.performed += OnVrTriggerPerformed;
            }
        }

        private void OnPcLeftClickPerformed(InputAction.CallbackContext ctx)
        {
            if (!ctx.performed || !isActiveAndEnabled)
                return;

            // PC-only binding (VR uses XR controller trigger)
            if (XRSettings.isDeviceActive)
                return;

            HandlePcLeftClickInput(virtualPlayback: false);
        }

        /// <summary>
        /// Processes a PC Left-Click input with the Settings-Menu-Open guard (ignored whenever Settings menu is open).
        /// </summary>
        public bool HandlePcLeftClickInput(bool virtualPlayback = false)
        {
            if (IsSettingsMenuOpen())
                return false;
            if (!virtualPlayback && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
                return false;

            NotifyTriggerInputPress(virtualPlayback);
            return true;
        }

        private bool IsSettingsMenuOpen()
        {
            if (menuController == null)
                return false;
            var inputPlace = menuController.GetComponent<SettingsMenuInputAndPlacement>();
            return inputPlace != null && inputPlace.IsOpen;
        }

        private void OnVrTriggerPerformed(InputAction.CallbackContext ctx)
        {
            if (!ctx.performed || !isActiveAndEnabled)
                return;

            HandleVrTriggerInput(virtualPlayback: false);
        }

        /// <summary>
        /// Processes a VR Trigger input with strict Settings-Menu-Open guard:
        /// while the Settings menu is open, VR triggers NEVER fire climax countdown or outburst anywhere.
        /// </summary>
        public bool HandleVrTriggerInput(bool virtualPlayback = false)
        {
            if (IsSettingsMenuOpen())
                return false;

            if (!virtualPlayback && XRSettings.isDeviceActive && IsVrPointerOverSettingsUi())
                return false;

            NotifyTriggerInputPress(virtualPlayback);
            return true;
        }

        private bool IsVrPointerOverSettingsUi()
        {
            if (EventSystem.current == null)
                return false;

            if (menuController != null)
            {
                var inputPlace = menuController.GetComponent<SettingsMenuInputAndPlacement>();
                if (inputPlace != null && !inputPlace.IsOpen)
                    return false;
            }

            return EventSystem.current.IsPointerOverGameObject();
        }

        private void EnsureCumAudioSource()
        {
            if (_cumAudioAnchor == null)
            {
                Transform existing = transform.Find("CumAudioAnchor");
                if (existing != null)
                {
                    _cumAudioAnchor = existing;
                }
                else
                {
                    var go = new GameObject("CumAudioAnchor");
                    go.transform.SetParent(transform, worldPositionStays: false);
                    _cumAudioAnchor = go.transform;
                }
            }

            if (_cumAudioSource == null)
            {
                _cumAudioSource = _cumAudioAnchor.GetComponent<AudioSource>();
                if (_cumAudioSource == null)
                    _cumAudioSource = _cumAudioAnchor.gameObject.AddComponent<AudioSource>();
                _cumAudioSource.playOnAwake = false;
                _cumAudioSource.loop = false;
                _cumAudioSource.spatialBlend = cumSpatialBlend;
                _cumAudioSource.rolloffMode = AudioRolloffMode.Logarithmic;
                _cumAudioSource.minDistance = 0.35f;
                _cumAudioSource.maxDistance = 3.5f;
                _cumAudioSource.dopplerLevel = 0f;
            }
        }

        private void UpdateCumAnchorPosition()
        {
            if (_cumAudioAnchor == null)
                return;

            if (softBody != null && softBody.breastLeft != null && softBody.breastRight != null)
                _cumAudioAnchor.position = 0.5f * (softBody.breastLeft.position + softBody.breastRight.position);
            else
                _cumAudioAnchor.position = transform.position + Vector3.up * 0.9f;
        }

        private void ResolveReferencesIfNeeded()
        {
            if (faceController == null)
                faceController = GetComponent<CharacterFaceExpressionController>() ?? GetComponentInChildren<CharacterFaceExpressionController>(true);
            if (softBody == null)
                softBody = GetComponent<SoftBodyBreastController>() ?? GetComponentInChildren<SoftBodyBreastController>(true);
            if (motionPoseBlender == null)
                motionPoseBlender = GetComponent<MotionTransitionPoseBlender>() ?? FindFirstObjectByType<MotionTransitionPoseBlender>(FindObjectsInactive.Include);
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
            if (countdownHud == null)
                countdownHud = FindFirstObjectByType<ClimaxCountdownHud>(FindObjectsInactive.Include);
        }

        private void BindEvents()
        {
            if (!_eventsBound && menuController != null)
            {
                menuController.OnMotionSelectionTriggered += HandleMotionSelectionTriggered;
                menuController.OnSceneChanged += HandleSceneChanged;
                menuController.OnBpmAndSpeedChanged += HandleBpmAndSpeedChanged;
                _eventsBound = true;
            }

            if (!_volumeEventsBound && advancedSettings != null)
            {
                advancedSettings.OnEffectiveVoiceVolumeChanged += HandleEffectiveVoiceVolumeChanged;
                advancedSettings.OnEffectiveSeVolumeChanged += HandleEffectiveSeVolumeChanged;
                advancedSettings.OnVoiceIntervalRangeChanged += HandleVoiceIntervalRangeChanged;
                _volumeEventsBound = true;
            }
        }

        private void UnbindEvents()
        {
            if (_eventsBound && menuController != null)
            {
                menuController.OnMotionSelectionTriggered -= HandleMotionSelectionTriggered;
                menuController.OnSceneChanged -= HandleSceneChanged;
                menuController.OnBpmAndSpeedChanged -= HandleBpmAndSpeedChanged;
            }
            _eventsBound = false;

            if (_volumeEventsBound && advancedSettings != null)
            {
                advancedSettings.OnEffectiveVoiceVolumeChanged -= HandleEffectiveVoiceVolumeChanged;
                advancedSettings.OnEffectiveSeVolumeChanged -= HandleEffectiveSeVolumeChanged;
                advancedSettings.OnVoiceIntervalRangeChanged -= HandleVoiceIntervalRangeChanged;
            }
            _volumeEventsBound = false;
        }

        private void SyncVolumesFromAdvancedSettings()
        {
            if (advancedSettings == null)
                return;

            float voiceTarget = advancedSettings.EffectiveVoiceVolume01;
            if (Mathf.Abs(EffectiveVoiceVolume01 - voiceTarget) > 1e-4f)
            {
                EffectiveVoiceVolume01 = voiceTarget;
                ApplyVoiceVolumeToFaceAudioSource();
            }

            float seTarget = advancedSettings.EffectiveSeVolume01;
            if (Mathf.Abs(EffectiveSeVolume01 - seTarget) > 1e-4f)
            {
                EffectiveSeVolume01 = seTarget;
                ApplySeVolumeToCumAudioSource();
            }

            SetNormalIntervalRange(advancedSettings.VoiceIntervalMinSec, advancedSettings.VoiceIntervalMaxSec);
        }

        private void HandleVoiceIntervalRangeChanged(float minSec, float maxSec)
        {
            SetNormalIntervalRange(minSec, maxSec);
        }

        private void HandleEffectiveVoiceVolumeChanged(float gain01)
        {
            EffectiveVoiceVolume01 = Mathf.Clamp01(gain01);
            ApplyVoiceVolumeToFaceAudioSource();
        }

        private void HandleEffectiveSeVolumeChanged(float gain01)
        {
            EffectiveSeVolume01 = Mathf.Clamp01(gain01);
            ApplySeVolumeToCumAudioSource();
        }

        private void ApplyVoiceVolumeToFaceAudioSource()
        {
            if (faceController != null && faceController.voiceAudioSource != null)
                faceController.voiceAudioSource.volume = EffectiveVoiceVolume01;
        }

        private void ApplySeVolumeToCumAudioSource()
        {
            if (_cumAudioSource != null)
                _cumAudioSource.volume = Mathf.Clamp01(cumBaseVolume * EffectiveSeVolume01);
        }

        private void PrewarmCumOnsetCache()
        {
            if (cumClips == null) return;
            for (int i = 0; i < cumClips.Length; i++)
                if (cumClips[i] != null)
                    ResolveCumOnsetOffsetSec(cumClips[i]);
        }

        public float ResolveCumOnsetOffsetSec(AudioClip clip)
        {
            if (clip == null) return 0f;
            if (_cumOnsetOffsetCache.TryGetValue(clip, out float cached))
                return cached;
            float offset = ComputeLeadingSilenceOffsetSec(clip);
            _cumOnsetOffsetCache[clip] = offset;
            return offset;
        }

        private static float ComputeLeadingSilenceOffsetSec(AudioClip clip)
        {
            if (clip == null || clip.samples <= 0 || clip.channels <= 0 || clip.frequency <= 0)
                return 0f;
            if (clip.loadState == AudioDataLoadState.Unloaded)
                clip.LoadAudioData();
            if (clip.loadState != AudioDataLoadState.Loaded)
                return 0f;

            float[] data = new float[clip.samples * clip.channels];
            if (!clip.GetData(data, 0))
                return 0f;

            float peak = 0f;
            for (int i = 0; i < data.Length; i++)
            {
                float a = Mathf.Abs(data[i]);
                if (a > peak) peak = a;
            }
            if (peak < 1e-4f) return 0f;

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
            if (firstIdx <= 0) return 0f;

            float onsetSec = firstIdx / (float)clip.frequency;
            if (onsetSec < MinSkipOnsetSec) return 0f;
            return Mathf.Clamp(onsetSec - OnsetPreRollSec, 0f, Mathf.Max(0f, clip.length - 0.10f));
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
